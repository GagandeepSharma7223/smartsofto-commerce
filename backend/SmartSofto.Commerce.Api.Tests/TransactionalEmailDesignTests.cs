using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Api.Tests;

public sealed class TransactionalEmailDesignTests
{
    [Fact]
    public void RendersFictionalExamplesWithConsistentHtmlAndPlainText()
    {
        var template = new TransactionalEmail("FreshMooz", true);
        var origin = new Uri("https://freshmooz.com");
        var link = ("View Order", "https://freshmooz.com/order/12084");
        var examples = new Dictionary<string, TransactionalMessage>
        {
            ["verification"] = template.Verification("483052", 7, false),
            ["verification-email-change"] = template.Verification("924105", 7, true),
            ["welcome"] = template.Welcome("Hello Maya <Patel>", origin),
            ["password-reset"] = template.PasswordReset("https://example.invalid/reset-password#email=maya%40example.invalid&token=fictional%2Breset", "24 hours"),
            ["confirmation-single-free-delivery"] = template.Compose("Order confirmed", "Hello Maya, your order is confirmed.",
                link, [("Order", "FM12084"), ("Order date", "18 Dec 2026"), ("Payment status", "Paid via Razorpay"), ("Delivery", "Free delivery"),
                    ("Order total", "INR 240.00"), ("Amount paid", "INR 240.00")],
                [new("Fresh Paneer", "200 g", "2 packs", 120, 240, 0)], "Confirmed", storefront: origin),
            ["confirmation-multiple-discounted-with-invoice"] = template.Compose("Order confirmed", "Hello Maya, your order is confirmed.",
                link, [("Order", "FM12084"), ("Order date", "18 Dec 2026"), ("Payment status", "Paid via Razorpay"), ("Delivery", "INR 40.00"),
                    ("Order total", "INR 520.00"), ("Amount paid", "INR 520.00"),
                    ("Delivery address", "Maya Patel, 24 Example Lane, Gurugram, Haryana 122001"), ("Attached invoice", "FM-INV-12084")],
                [new("Fresh Paneer — family pack with an extended product name for narrow screens", "500 g", "2 packs", 220, 400, 40),
                    new("Plain Dahi", "400 g", "1 tub", 80, 80, 0)], "Confirmed",
                note: "You can also download the invoice from your order.", storefront: origin),
            ["invoice-available"] = template.Compose("Your FreshMooz invoice", "Hello Maya, your invoice is ready to download from your order.",
                ("Download Invoice", link.Item2 + "#invoice"), [("Order", "FM12084"), ("Invoice", "FM-INV-12084")],
                status: "Invoice available", storefront: origin),
            ["delivered"] = template.Compose("Order delivered", "Hello Maya, your order has been delivered.",
                link, [("Order", "FM12084")], status: "Delivered", storefront: origin),
            ["cancelled"] = template.Compose("Order cancelled", "Hello Maya, your order has been cancelled.",
                link, [("Order", "FM12084"), ("Cancellation reason", "Duplicate order")], status: "Cancelled", storefront: origin),
            ["dispatched"] = OrderEmailContent.Dispatch(template, "Hello Maya", "FM12084", DateTime.UnixEpoch.AddDays(20805), new(link.Item2), origin),
            ["cancellation-requested"] = OrderEmailContent.CancellationUpdate(template, SmartSofto.Commerce.Domain.Models.CustomerEmailKind.CancellationRequested,
                "Hello Maya", "FM12084", new(link.Item2), origin),
            ["cancellation-rejected"] = OrderEmailContent.CancellationUpdate(template, SmartSofto.Commerce.Domain.Models.CustomerEmailKind.CancellationRejected,
                "Hello Maya", "FM12084", new(link.Item2), origin),
            ["cancellation-refund-pending"] = OrderEmailContent.CancellationUpdate(template, SmartSofto.Commerce.Domain.Models.CustomerEmailKind.CancellationRefundRequired,
                "Hello Maya", "FM12084", new(link.Item2), origin),
            ["refund-processing"] = OrderEmailContent.RefundUpdate(template, SmartSofto.Commerce.Domain.Models.CustomerEmailKind.RefundProcessing,
                "Hello Maya", "FM12084", "rfnd_fictional", 12345678, false, new(link.Item2), origin),
            ["refund-failed"] = OrderEmailContent.RefundUpdate(template, SmartSofto.Commerce.Domain.Models.CustomerEmailKind.RefundFailed,
                "Hello Maya", "FM12084", "rfnd_fictional", 52000, true, new(link.Item2), origin),
            ["refund-full"] = Refund("Full", "520.00"),
            ["refund-partial"] = Refund("Partial", "80.00")
        };

        foreach (var (name, kind) in new (string, CustomerEmailKind)[]
        {
            ("support-received", CustomerEmailKind.SupportReceived), ("support-replied", CustomerEmailKind.SupportReply),
            ("support-information", CustomerEmailKind.SupportInformation), ("support-resolved", CustomerEmailKind.SupportResolved),
            ("support-staff", CustomerEmailKind.SupportStaff)
        })
            examples[name] = SupportEmailContent.Compose(template, kind, 42,
                kind == CustomerEmailKind.SupportStaff ? new Uri("https://admin.freshmooz.com") : origin, "Hello Maya")!;

        TransactionalMessage Refund(string scope, string amount) => template.Compose(
            $"{scope} refund processed", "Hello Maya, Razorpay has processed your refund.",
            link, [("Order", "FM12084"), ("Refund reference", "rfnd_fictional"), ("Refund amount", $"INR {amount}")],
            status: "Processed by Razorpay", note: "Your payment provider will post the credit to your original payment method.", storefront: origin);

        foreach (var email in examples.Values)
        {
            Assert.Contains($"<title>{System.Net.WebUtility.HtmlEncode(email.Subject)}</title>", email.Html);
            Assert.StartsWith(email.Subject, email.Text);
            Assert.Contains("max-width:600px", email.Html);
            Assert.Contains("alt=\"FreshMooz\"", email.Html);
            Assert.Contains("The FreshMooz Team", email.Text);
            Assert.Contains($"© {DateTime.UtcNow.Year} FreshMooz", email.Text);
            Assert.DoesNotContain("Standard Paneer", email.Html);
            Assert.DoesNotContain("<script", email.Html);
            Assert.Contains("mso-hide:all", email.Html);
        }
        Assert.Contains("Maya &lt;Patel&gt;", examples["welcome"].Html);
        Assert.Contains("7 minutes", examples["verification"].Text);
        Assert.DoesNotContain("/products", examples["verification"].Html);
        Assert.Contains("#email=maya%40example.invalid&amp;token=fictional%2Breset", examples["password-reset"].Html);
        Assert.DoesNotContain("?email=", examples["password-reset"].Text);
        Assert.Equal("INR 1,23,456.78", TransactionalEmail.Money(123456.78m));
        var multiple = examples["confirmation-multiple-discounted-with-invoice"];
        Assert.Contains("Plain Dahi", multiple.Html);
        Assert.Contains("Discount: INR 40.00", multiple.Text);
        Assert.Contains("overflow-wrap:anywhere", multiple.Html);
        Assert.DoesNotContain("Attached invoice", examples["confirmation-single-free-delivery"].Text);

        var directory = Environment.GetEnvironmentVariable("FRESHMOOZ_EMAIL_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        foreach (var (name, email) in examples)
        {
            File.WriteAllText(Path.Combine(directory, name + ".html"), email.Html.Replace(
                "https://freshmooz.com/media/logo.png", "logo.png", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(directory, name + ".txt"), email.Text);
        }
        var list = string.Join("\n", examples.Select(example =>
            $"<li><a href=\"{example.Key}.html\">{System.Net.WebUtility.HtmlEncode(example.Value.Subject)}</a> · <a href=\"{example.Key}.txt\">Plain text</a></li>"));
        var widths = string.Join("\n", new[] { 320, 375, 390, 430, 600 }.Select(width =>
            $"<iframe title=\"{width}px order preview\" style=\"width:{width}px;max-width:100%;height:1440px;border:1px solid #e4ded2;\" src=\"confirmation-multiple-discounted-with-invoice.html\"></iframe>"));
        var imageFree = System.Text.RegularExpressions.Regex.Replace(multiple.Html, "<img[^>]+>", "");
        File.WriteAllText(Path.Combine(directory, "images-off-zoom.html"),
            imageFree.Replace("<head>", "<head><style>body {zoom: 1.25}</style>", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(directory, "index.html"), $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>FreshMooz email previews</title></head>
            <body style="background:#F6F2E9;color:#173628;font:16px/1.6 Arial,sans-serif;margin:24px;">
            <h1>FreshMooz email previews</h1><p>Fictional data. <a href="images-off-zoom.html">Images off and 125% zoom</a></p><ul>{list}</ul>
            <h2>Order confirmation from 320 to 600 pixels</h2>
            <div style="display:flex;flex-wrap:wrap;gap:16px;">
            {widths}
            </div></body></html>
            """);
    }
}
