using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SmartSofto.Commerce.Infrastructure.Services;

public sealed class DeliveryPhoneKeyRing
{
    private const int TagSize = 16;
    private const int NonceSize = 12;
    private const string Failure = "Delivery phone protection is unavailable.";
    private readonly Dictionary<string, byte[]> keys;
    public string ActiveKeyId { get; }

    public DeliveryPhoneKeyRing(string activeKeyId, IReadOnlyDictionary<string, byte[]> keyMaterial)
    {
        if (string.IsNullOrEmpty(activeKeyId) || keyMaterial.Count == 0 || !keyMaterial.ContainsKey(activeKeyId)
            || keyMaterial.Any(pair => !Regex.IsMatch(pair.Key, @"\A[A-Za-z0-9_-]{1,64}\z") || pair.Value.Length != 32)
            || keyMaterial.Values.Select(Convert.ToBase64String).Distinct(StringComparer.Ordinal).Count() != keyMaterial.Count)
            throw new CryptographicException(Failure);
        keys = keyMaterial.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
        ActiveKeyId = activeKeyId;
    }

    internal IEnumerable<KeyValuePair<string, string>> Fingerprints() =>
        keys.Select(pair => KeyValuePair.Create(pair.Key, Convert.ToHexString(SHA256.HashData(pair.Value))));

    public static DeliveryPhoneKeyRing Load(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || new FileInfo(path).LinkTarget != null)
                throw new CryptographicException(Failure);
            if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) &
                (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                 UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new CryptographicException(Failure);
            using var input = File.OpenRead(path);
            using var json = JsonDocument.Parse(input);
            var items = json.RootElement.GetProperty("keys").EnumerateObject()
                .ToDictionary(item => item.Name, item => item.Value.GetBytesFromBase64(), StringComparer.Ordinal);
            try { return new DeliveryPhoneKeyRing(json.RootElement.GetProperty("activeKeyId").GetString()!, items); }
            finally { foreach (var key in items.Values) CryptographicOperations.ZeroMemory(key); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new CryptographicException(Failure);
        }
    }

    internal (string Envelope, string Nonce) Protect(string phone, string context)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintext = Encoding.UTF8.GetBytes(phone);
        try
        {
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[TagSize];
            using var aes = new AesGcm(keys[ActiveKeyId], TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData(ActiveKeyId, context));
            return ($"v1.{ActiveKeyId}.{Convert.ToBase64String(nonce)}.{Convert.ToBase64String(ciphertext)}.{Convert.ToBase64String(tag)}",
                Convert.ToHexString(nonce));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    internal (string Phone, string KeyId) Unprotect(string envelope, string context)
    {
        try
        {
            var parts = envelope.Split('.');
            if (parts.Length != 5 || parts[0] != "v1" || !keys.TryGetValue(parts[1], out var key))
                throw new CryptographicException(Failure);
            var ciphertext = Convert.FromBase64String(parts[3]);
            var plaintext = new byte[ciphertext.Length];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(Convert.FromBase64String(parts[2]), ciphertext, Convert.FromBase64String(parts[4]),
                    plaintext, AssociatedData(parts[1], context));
                return (Encoding.UTF8.GetString(plaintext), parts[1]);
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new CryptographicException(Failure);
        }
    }

    private static byte[] AssociatedData(string keyId, string context) => Encoding.UTF8.GetBytes($"FreshMooz/delivery-phone/v1/{keyId}/{context}");
}
