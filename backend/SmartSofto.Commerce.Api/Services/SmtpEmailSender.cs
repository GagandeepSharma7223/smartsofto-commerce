using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using SmartSofto.Commerce.Api.Settings;
using SmartSofto.Commerce.Application.Interfaces;

namespace SmartSofto.Commerce.Api.Services
{
    public class SmtpEmailSender : IEmailSender
    {
        private readonly SmtpSettings _settings;
        internal bool UsesTls => _settings.EnableSsl;

        public SmtpEmailSender(IOptions<SmtpSettings> options)
        {
            _settings = options.Value;
        }

        public Task SendAsync(string toEmail, string subject, string htmlBody) =>
            SendAsync(toEmail, new(subject, htmlBody, ""), CancellationToken.None);

        public async Task SendAsync(string toEmail, TransactionalMessage email, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_settings.Host) || string.IsNullOrWhiteSpace(_settings.FromEmail))
            {
                throw new InvalidOperationException("SMTP settings are not configured.");
            }

            if (toEmail.Any(char.IsControl) || email.Subject.Any(char.IsControl)
                || !MailAddress.TryCreate(toEmail, out var recipient) || recipient.Address != toEmail)
                throw new FormatException("Invalid email envelope.");

            using var message = new MailMessage
            {
                From = new MailAddress(_settings.FromEmail, _settings.FromName),
                Subject = email.Subject,
                Body = email.Html,
                IsBodyHtml = true
            };

            message.To.Add(recipient);
            if (!string.IsNullOrEmpty(email.Text))
            {
                message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(email.Text, System.Text.Encoding.UTF8, "text/plain"));
                message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(email.Html, System.Text.Encoding.UTF8, "text/html"));
            }
            if (email.InvoicePdf != null)
                message.Attachments.Add(new Attachment(new MemoryStream(email.InvoicePdf, writable: false), "invoice.pdf", "application/pdf"));
            using var client = new SmtpClient(_settings.Host, _settings.Port)
            {
                EnableSsl = _settings.EnableSsl
            };

            if (!string.IsNullOrWhiteSpace(_settings.Username))
            {
                client.Credentials = new NetworkCredential(_settings.Username, _settings.Password);
            }

            await client.SendMailAsync(message, ct);
        }
    }
}
