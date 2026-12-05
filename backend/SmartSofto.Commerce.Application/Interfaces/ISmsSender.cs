namespace SmartSofto.Commerce.Application.Interfaces;

public interface ISmsSender
{
    bool IsConfigured { get; }
    Task SendAsync(string destinationE164, string message, CancellationToken cancellationToken);
}
