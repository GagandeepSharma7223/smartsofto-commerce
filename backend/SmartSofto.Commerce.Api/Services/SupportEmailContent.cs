using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Api.Services;

internal static class SupportEmailContent
{
    internal static TransactionalMessage? Compose(TransactionalEmail template, CustomerEmailKind kind,
        long id, Uri origin, string greeting = "Hello")
    {
        var staff = kind == CustomerEmailKind.SupportStaff;
        var message = kind switch
        {
            CustomerEmailKind.SupportReceived => ("Support request received", "We received your support request. You can follow it from your account."),
            CustomerEmailKind.SupportReply => ("FreshMooz support replied", "There is a new response on your support request."),
            CustomerEmailKind.SupportInformation => ("More information needed", "Please open your support request to see what information we need."),
            CustomerEmailKind.SupportResolved => ("Support request resolved", "Your support request was marked resolved. You can reopen it from your account if the issue continues."),
            CustomerEmailKind.SupportStaff => ("Support request needs attention", "A new support request or customer reply is ready for review."),
            _ => default
        };
        if (message.Item1 == null) return null;
        var link = new Uri(origin, staff ? $"/support?id={id}" : $"/account-support?id={id}");
        return template.Compose(message.Item1, staff ? message.Item2 : $"{greeting}, {char.ToLowerInvariant(message.Item2[0])}{message.Item2[1..]}",
            (staff ? "Open Support Queue" : "View Support Request", link.AbsoluteUri), [("Support reference", $"FM-SUP-{id:D6}")]);
    }
}
