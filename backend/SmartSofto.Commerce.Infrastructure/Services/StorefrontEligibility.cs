using System.Globalization;
using Microsoft.Extensions.Configuration;
using SmartSofto.Commerce.Domain.Models;

namespace SmartSofto.Commerce.Infrastructure.Services;

public static class StorefrontEligibility
{
    public const string UnavailableMessage = "One or more products are no longer available online.";

    public static IQueryable<Product> OnlineEligible(this IQueryable<Product> products, IConfiguration? configuration)
    {
        var active = products.Where(product => product.IsActive);
        // Temporary setup compatibility applies only to pre-existing, not-yet-grouped SKUs.
        if (DateTimeOffset.TryParse(configuration?["Storefront:LegacyCatalogueBeforeUtc"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var cutoff))
        {
            var before = cutoff.UtcDateTime;
            return active.Where(product => (product.IsOnlineApproved && product.StorefrontProductGroup!.StorefrontCategory!.IsActive)
                || (product.StorefrontProductGroupId == null && product.CreatedAt < before));
        }
        return active.Where(product => product.IsOnlineApproved && product.StorefrontProductGroup!.StorefrontCategory!.IsActive);
    }
}
