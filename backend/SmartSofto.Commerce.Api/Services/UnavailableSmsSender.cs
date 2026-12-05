using SmartSofto.Commerce.Application.Interfaces;

namespace SmartSofto.Commerce.Api.Services;

public sealed class UnavailableSmsSender : ISmsSender
{
    public bool IsConfigured => false;

    public Task SendAsync(string destinationE164, string message, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("SMS verification is not configured.");
}
