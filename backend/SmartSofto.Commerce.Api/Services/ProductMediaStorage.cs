using SkiaSharp;

namespace SmartSofto.Commerce.Api.Services;

public sealed class ProductMediaException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class ProductMediaStorage(
    IConfiguration configuration,
    IWebHostEnvironment environment,
    ILogger<ProductMediaStorage> logger)
{
    public const int MaxImages = 8;
    public const long MaxFileBytes = 6 * 1024 * 1024;
    public const long MaxBatchBytes = 24 * 1024 * 1024;
    public const long MaxRequestBytes = 25 * 1024 * 1024;
    private const long MaxOutputBytes = 24 * 1024 * 1024;
    private const long MaxPixels = 16_000_000;
    private const int MaxDimension = 8192;
    private static readonly SemaphoreSlim EncodingSlots = new(2);

    private Uri? BaseUrl
    {
        get
        {
            if (!Uri.TryCreate(configuration["ProductMedia:PublicBaseUrl"], UriKind.Absolute, out var uri)
                || (uri.Scheme != "https" && !(environment.IsDevelopment() && uri.Scheme == "http" && uri.IsLoopback))
                || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return null;
            return uri;
        }
    }

    public string? Url(int productId, Guid imageId) =>
        BaseUrl is { } uri ? $"{uri.AbsoluteUri.TrimEnd('/')}/{productId}/{imageId:N}.webp" : null;

    public bool IsManagedUrl(int productId, string? value)
    {
        var prefix = BaseUrl is { } uri ? $"{uri.AbsoluteUri.TrimEnd('/')}/{productId}/" : null;
        return value is not null && prefix is not null
            && value.Length == prefix.Length + 32 + 5
            && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && value.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(value.AsSpan(prefix.Length, value.Length - prefix.Length - 5), "N", out _);
    }

    public void EnsureConfigured() => _ = GetRoot();

    public async Task EncodeAsync(IFormFile upload, Guid id, CancellationToken cancellationToken)
    {
        if (upload.Length is <= 0 or > MaxFileBytes)
            throw new ProductMediaException(400, "Each image must be non-empty and at most 6 MiB.");

        var directory = Path.Combine(GetRoot(), "staging");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(directory);
        else
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await EncodingSlots.WaitAsync(cancellationToken);
        try
        {
            using var input = upload.OpenReadStream();
            using var codec = SKCodec.Create(input);
            if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
                throw new ProductMediaException(400, "Upload a valid JPEG, PNG or WebP image.");

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0 || info.Width > MaxDimension || info.Height > MaxDimension
                || (long)info.Width * info.Height > MaxPixels)
                throw new ProductMediaException(400, "Images must be at most 16 megapixels and 8192 pixels on either side.");
            if (codec.FrameCount > 1)
                throw new ProductMediaException(400, "Animated images are not supported.");

            // Decode fully and reject truncated inputs. The new file contains pixels only, not the original metadata.
            using var colorSpace = SKColorSpace.CreateSrgb();
            using var image = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888,
                SKAlphaType.Premul, colorSpace));
            if (codec.GetPixels(image.Info, image.GetPixels(), image.RowBytes, SKCodecOptions.Default) != SKCodecResult.Success)
                throw new ProductMediaException(400, "The image is damaged or incomplete.");

            using var upright = Orient(image, codec.EncodedOrigin);
            using var pixels = (upright ?? image).PeekPixels();
            using var encoded = pixels.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 75));
            if (encoded is null || encoded.Size > MaxOutputBytes)
                throw new ProductMediaException(400, "This image could not be optimized within the 24 MiB output limit.");

            cancellationToken.ThrowIfCancellationRequested();
            using var output = new FileStream(Path.Combine(directory, $"{id:N}.webp"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            encoded.SaveTo(output);
            output.Flush(flushToDisk: true);
        }
        finally
        {
            EncodingSlots.Release();
        }
    }

    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return null;
        int width = source.Width, height = source.Height;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(new SKImageInfo(swap ? height : width, swap ? width : height,
            source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        var transform = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix { ScaleX = -1, ScaleY = 1, TransX = width, Persp2 = 1 },
            SKEncodedOrigin.BottomRight => new SKMatrix { ScaleX = -1, ScaleY = -1, TransX = width, TransY = height, Persp2 = 1 },
            SKEncodedOrigin.BottomLeft => new SKMatrix { ScaleX = 1, ScaleY = -1, TransY = height, Persp2 = 1 },
            SKEncodedOrigin.LeftTop => new SKMatrix { SkewX = 1, SkewY = 1, Persp2 = 1 },
            SKEncodedOrigin.RightTop => new SKMatrix { SkewX = -1, SkewY = 1, TransX = height, Persp2 = 1 },
            SKEncodedOrigin.RightBottom => new SKMatrix { SkewX = -1, SkewY = -1, TransX = height, TransY = width, Persp2 = 1 },
            SKEncodedOrigin.LeftBottom => new SKMatrix { SkewX = 1, SkewY = -1, TransY = width, Persp2 = 1 },
            _ => SKMatrix.Identity
        };
        canvas.SetMatrix(transform);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    public void Publish(int productId, Guid id)
    {
        var root = GetRoot();
        var destination = PublishedPath(root, productId, id);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(Path.Combine(root, "staging", $"{id:N}.webp"), destination);
    }

    public void Remove(int productId, Guid id, bool published)
    {
        try
        {
            var root = GetRoot();
            File.Delete(published ? PublishedPath(root, productId, id) : Path.Combine(root, "staging", $"{id:N}.webp"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not clean up managed image {ImageId} for product {ProductId}.", id, productId);
        }
    }

    private string GetRoot()
    {
        var root = configuration["ProductMedia:RootPath"];
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) || BaseUrl is null)
            throw new ProductMediaException(503, "Product image storage is not configured.");

        root = Path.GetFullPath(root);
        if (Path.GetPathRoot(root) == root || IsWithin(environment.ContentRootPath, root)
            || IsWithin(AppContext.BaseDirectory, root))
            throw new ProductMediaException(503, "Product media must be stored outside the application directory.");
        return root;
    }

    private static bool IsWithin(string parent, string path)
    {
        var relative = Path.GetRelativePath(parent, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }

    private static string PublishedPath(string root, int productId, Guid id) =>
        Path.Combine(root, "published", productId.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{id:N}.webp");
}
