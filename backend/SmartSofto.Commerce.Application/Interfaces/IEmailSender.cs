namespace SmartSofto.Commerce.Application.Interfaces
{
    public interface IEmailSender
    {
        Task SendAsync(string toEmail, string subject, string htmlBody);
        Task SendAsync(string toEmail, TransactionalMessage message, CancellationToken ct) =>
            throw new NotSupportedException("This sender does not support transactional messages.");
    }

    public sealed record TransactionalMessage(string Subject, string Html, string Text, byte[]? InvoicePdf = null);
}
