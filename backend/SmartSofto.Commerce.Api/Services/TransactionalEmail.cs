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

    internal string Verification(string code, int minutes, bool changingEmail) => Render(
        changingEmail ? "Confirm your new email address" : "Verify your email address",
        changingEmail ? "Enter this code to confirm the new email address for your account."
            : "Enter this code to verify your email address.",
        "If you didn’t request this code, you can ignore this email. Keep the code private.",
        code: code, detail: $"This code expires in {minutes} minutes.");

    internal string PasswordReset(string link) => Render("Reset your password",
        "Use the link below to choose a new password for your account.",
        "If you didn’t request a password reset, you can ignore this email. Keep the reset link private.",
        actionLabel: "Reset password", actionUrl: link);

    internal static Uri? StorefrontOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IdnHost is "freshmooz.com" or "www.freshmooz.com" && uri.IsDefaultPort
        && (string.Equals(value, $"https://{uri.IdnHost}", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, $"https://{uri.IdnHost}/", StringComparison.OrdinalIgnoreCase)) ? uri : null;

    internal TransactionalMessage Notification(string title, string message, string detail, string label, Uri link, byte[]? invoicePdf = null)
    {
        const string footer = "FreshMooz is operated by Standard Paneer Gurugram.";
        return new(title, Render(title, message, footer, detail: detail, actionLabel: label, actionUrl: link.AbsoluteUri,
                preview: message),
            $"{title}\n\n{message}\n\n{detail}\n\n{label}: {link.AbsoluteUri}\n\n{footer}", invoicePdf);
    }

    // All content slots accept plain text. Encode URLs separately at the attribute boundary.
    internal string Render(string title, string message, string footer, string? code = null,
        string? detail = null, string? actionLabel = null, string? actionUrl = null, string? preview = null)
    {
        const string font = "Manrope, Arial, Helvetica, sans-serif";
        var ink = IsFreshMooz ? "#173628" : "#24303a";
        var background = IsFreshMooz ? "#fbf8f1" : "#f5f6f7";
        var brand = WebUtility.HtmlEncode(BrandName);
        var logo = IsFreshMooz
            ? """<img src="https://freshmooz.com/media/logo.png" alt="FreshMooz" width="132" style="display:block;width:132px;max-width:100%;height:auto;border:0;">"""
            : "";
        var codeBlock = code is null ? "" : $"""
            <table role="presentation" cellspacing="0" cellpadding="0" width="100%" style="margin:20px 0;background:{background};">
              <tr><td align="center" style="padding:16px;color:{ink};font-family:Consolas,monospace;font-size:30px;font-weight:bold;letter-spacing:5px;">{WebUtility.HtmlEncode(code)}</td></tr>
            </table>
            """;
        var action = actionUrl is null || actionLabel is null ? "" : $"""
            <table role="presentation" cellspacing="0" cellpadding="0" style="margin:20px 0;">
              <tr><td bgcolor="{ink}" style="padding:12px 20px;">
                <a href="{WebUtility.HtmlEncode(actionUrl)}" style="color:#ffffff;text-decoration:underline;font-weight:bold;">{WebUtility.HtmlEncode(actionLabel)}</a>
              </td></tr>
            </table>
            """;
        var detailBlock = detail is null ? "" : $"<p style=\"margin:16px 0 0;\">{WebUtility.HtmlEncode(detail).Replace("\n", "<br>")}</p>";
        var previewBlock = preview is null ? "" : $"<div style=\"display:none;max-height:0;overflow:hidden;\">{WebUtility.HtmlEncode(preview)}</div>";
        return $"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{WebUtility.HtmlEncode(title)}</title></head>
            <body style="margin:0;background:{background};">
              {previewBlock}
              <table role="presentation" cellspacing="0" cellpadding="0" width="100%" style="background:{background};">
                <tr><td align="center" style="padding:24px 12px;">
                  <!--[if mso]><table role="presentation" width="600"><tr><td><![endif]-->
                  <table role="presentation" cellspacing="0" cellpadding="0" width="100%" style="max-width:600px;background:#ffffff;border-top:4px solid {ink};">
                    <tr><td style="padding:24px;font-family:{font};font-size:16px;line-height:1.5;color:#1d241f;">
                      {logo}
                      <p style="margin:12px 0;color:{ink};font-weight:bold;">{brand}</p>
                      <h1 style="margin:0 0 12px;color:{ink};font-size:24px;line-height:1.25;">{WebUtility.HtmlEncode(title)}</h1>
                      <p style="margin:0;">{WebUtility.HtmlEncode(message)}</p>
                      {codeBlock}{detailBlock}{action}
                      <p style="margin:24px 0 0;padding-top:16px;border-top:1px solid #ddd4c4;font-size:14px;color:#5f685f;">{WebUtility.HtmlEncode(footer)}</p>
                    </td></tr>
                  </table>
                  <!--[if mso]></td></tr></table><![endif]-->
                </td></tr>
              </table>
            </body></html>
            """;
    }
}
