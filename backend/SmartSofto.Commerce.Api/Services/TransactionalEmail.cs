using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Infrastructure;

namespace SmartSofto.Commerce.Api.Services;

internal sealed record TransactionalEmail(string BrandName, bool IsFreshMooz)
{
    internal static async Task<TransactionalEmail> ForTenantAsync(ApplicationDbContext db, int tenantId, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().Where(x => x.Id == tenantId)
            .Select(x => new { x.Code, x.Name }).SingleOrDefaultAsync(ct);
        return string.Equals(tenant?.Code, "freshmooz", StringComparison.OrdinalIgnoreCase)
            ? new("FreshMooz", true)
            : new(string.IsNullOrWhiteSpace(tenant?.Name) ? "Your account" : tenant.Name, false);
    }

    internal static Uri? StorefrontOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IdnHost is "freshmooz.com" or "www.freshmooz.com" && uri.IsDefaultPort
        && (string.Equals(value, $"https://{uri.IdnHost}", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, $"https://{uri.IdnHost}/", StringComparison.OrdinalIgnoreCase)) ? uri : null;

    internal TransactionalMessage Verification(string code, int minutes, bool changingEmail) => Compose(
        changingEmail ? "Confirm your new email address" : "Your email verification code",
        changingEmail ? "Enter this code to confirm your new email address." : "Enter this code to verify the email address for your account.",
        code: code,
        details: [("Code expires in", minutes == 1 ? "1 minute" : $"{minutes} minutes")],
        note: "If you didn’t request this code, you can ignore this email. Keep the code private.");

    internal TransactionalMessage PasswordReset(string link, string? expiry = null) => Compose(
        "Reset your password", "We received a request to reset the password for your account.",
        action: ("Reset Password", link), details: expiry == null ? null : [("Link expires in", expiry)],
        note: "If you didn’t request a reset, you can ignore this email. Keep the reset link private.");

    internal TransactionalMessage Welcome(string greeting, Uri origin) => Compose(
        "Welcome to FreshMooz", $"{greeting}, your email is verified. Welcome to FreshMooz.",
        action: ("Start Shopping", new Uri(origin, "/products").AbsoluteUri), storefront: origin);

    internal static string Money(decimal value) =>
        "INR " + value.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-IN"));

    internal TransactionalMessage Compose(string title, string message, (string Label, string Url)? action = null,
        IReadOnlyList<(string Label, string Value)>? details = null, IReadOnlyList<EmailOrderLine>? items = null,
        string? status = null, string? note = null, string? code = null,
        Uri? storefront = null, byte[]? invoicePdf = null)
    {
        const string tagline = "Quality products. Honest information. Easy ordering.";
        const string cream = "#F6F2E9";
        var ink = IsFreshMooz ? "#173628" : "#24303a";
        var signature = IsFreshMooz ? "The FreshMooz Team" : BrandName;
        var copyright = $"© {DateTime.UtcNow.Year} {BrandName}";
        var logo = IsFreshMooz
            ? """<img src="https://freshmooz.com/media/logo.png" alt="FreshMooz" width="132" style="display:block;width:132px;max-width:100%;height:auto;border:0;">"""
            : "";
        var links = IsFreshMooz && StorefrontOrigin(storefront?.AbsoluteUri) is { } origin
            ? new[] { ("Contact Us", new Uri(origin, "/contact").AbsoluteUri), ("My Orders", new Uri(origin, "/orders").AbsoluteUri),
                ("Privacy Policy", new Uri(origin, "/privacy-policy").AbsoluteUri) }
            : [];
        var text = new List<string> { title, "", message };
        var body = new System.Text.StringBuilder();
        if (status != null)
        {
            body.Append($"<p style=\"margin:0 0 16px;color:{ink};font-size:14px;font-weight:bold;\"><span style=\"background:#edf4ed;padding:5px 9px;\">{Encode(status)}</span></p>");
            text.Add($"Status: {status}");
        }
        body.Append(Paragraph(message));
        if (code != null)
        {
            body.Append($"""<table role="presentation" width="100%" cellspacing="0" cellpadding="0"><tr><td align="center" bgcolor="{cream}" style="padding:18px;color:{ink};font-family:Consolas,monospace;font-size:32px;font-weight:bold;letter-spacing:5px;">{Encode(code)}</td></tr></table>""");
            text.Add($"Verification code: {code}");
        }
        if (items is { Count: > 0 }) RenderItems(body, text, items);
        if (details is { Count: > 0 })
        {
            body.Append($"""<table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:16px 0;background:{cream};table-layout:fixed;">""");
            text.Add("");
            foreach (var (label, value) in details)
            {
                var weight = label == "Order total" ? "font-weight:bold;font-size:18px;" : "";
                body.Append($"""<tr><td width="38%" valign="top" style="padding:8px 12px;{weight}">{Encode(label)}</td><td align="right" style="padding:8px 12px;overflow-wrap:anywhere;word-wrap:break-word;{weight}">{Encode(value)}</td></tr>""");
                text.Add($"{label}: {value}");
            }
            body.Append("</table>");
        }
        if (action is { } button)
        {
            body.Append($"""
                <table role="presentation" cellspacing="0" cellpadding="0" style="margin:24px 0;"><tr><td bgcolor="{ink}" style="border-radius:4px;mso-padding-alt:12px 22px;">
                  <a href="{Encode(button.Url)}" style="display:inline-block;padding:12px 22px;mso-padding-alt:0;line-height:20px;color:#ffffff;text-decoration:underline;font-weight:bold;">{Encode(button.Label)}</a>
                </td></tr></table>
                """);
            text.Add("");
            text.Add($"{button.Label}: {button.Url}");
        }
        if (note != null)
        {
            body.Append(Paragraph(note));
            text.Add(note);
        }
        var footer = IsFreshMooz ? tagline : "";
        var htmlLinks = string.Join(" &nbsp;·&nbsp; ", links.Select(link =>
            $"<a href=\"{Encode(link.Item2)}\" style=\"color:{ink};text-decoration:underline;\">{Encode(link.Item1)}</a>"));
        text.AddRange(["", signature, footer, copyright]);
        text.AddRange(links.Select(link => $"{link.Item1}: {link.Item2}"));
        var html = $"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="color-scheme" content="light"><meta name="supported-color-schemes" content="light"><title>{Encode(title)}</title></head>
            <body style="margin:0;background:{cream};">
              <div style="display:none;font-size:1px;line-height:1px;max-height:0;max-width:0;overflow:hidden;mso-hide:all;">{Encode(message)}</div>
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="{cream}"><tr><td align="center" style="padding:20px 10px;">
                <!--[if mso]><table role="presentation" width="600"><tr><td><![endif]-->
                <table role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="#ffffff" style="max-width:600px;border-top:4px solid {ink};font-family:Arial,Helvetica,sans-serif;color:#1d241f;">
                  <tr><td bgcolor="#ffffff" style="padding:24px;background:#ffffff;border-bottom:1px solid #e4ded2;">{logo}<p style="margin:6px 0 0;font-weight:bold;color:{ink};">{Encode(BrandName)}</p></td></tr>
                  <tr><td style="padding:24px;font-size:16px;line-height:1.55;">
                    <h1 style="margin:0 0 14px;color:{ink};font-size:26px;line-height:1.2;">{Encode(title)}</h1>
                    {body}<p style="margin:24px 0 0;">{Encode(signature)}</p>
                  </td></tr>
                  <tr><td style="padding:18px 24px;border-top:1px solid #e4ded2;font-size:13px;line-height:1.6;color:#48594e;">
                    {(footer.Length == 0 ? "" : Encode(footer) + "<br>")}{Encode(copyright)}
                    {(htmlLinks.Length == 0 ? "" : "<br>" + htmlLinks)}
                  </td></tr>
                </table>
                <!--[if mso]></td></tr></table><![endif]-->
              </td></tr></table>
            </body></html>
            """;
        return new(title, html, string.Join("\n", text), invoicePdf);
    }

    private static void RenderItems(System.Text.StringBuilder html, List<string> text, IReadOnlyList<EmailOrderLine> items)
    {
        html.Append("""<h2 style="margin:24px 0 8px;color:#173628;font-size:18px;">Items ordered</h2>""");
        text.Add("");
        text.Add("Items ordered");
        foreach (var item in items)
        {
            var name = string.IsNullOrWhiteSpace(item.Variant) ? item.Name : $"{item.Name} · {item.Variant}";
            var price = $"{item.Quantity} × {Money(item.UnitPrice)}";
            var discount = item.Discount > 0 ? $"Discount: {Money(item.Discount)}" : null;
            html.Append($"""
                <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="table-layout:fixed;border-top:1px solid #e4ded2;">
                  <tr><td style="padding:12px 0;overflow-wrap:anywhere;word-wrap:break-word;"><strong>{Encode(name)}</strong><br>
                    <span style="font-size:14px;color:#48594e;">{Encode(price)}{(discount == null ? "" : "<br>" + Encode(discount))}</span>
                  </td><td width="35%" align="right" valign="top" style="padding:12px 0 12px 8px;"><strong>{Encode(Money(item.Total))}</strong></td></tr>
                </table>
                """);
            text.Add($"{name} | {price} | Line total: {Money(item.Total)}{(discount == null ? "" : $" | {discount}")}");
        }
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
    private static string Paragraph(string value) => $"<p style=\"margin:0 0 16px;\">{Encode(value)}</p>";
}

internal sealed record EmailOrderLine(string Name, string? Variant, string Quantity, decimal UnitPrice, decimal Total, decimal Discount);
