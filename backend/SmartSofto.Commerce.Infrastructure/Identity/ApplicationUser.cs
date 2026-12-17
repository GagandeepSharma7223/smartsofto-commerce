using Microsoft.AspNetCore.Identity;
using System;
using System.ComponentModel.DataAnnotations;

namespace SmartSofto.Commerce.Infrastructure.Identity
{
    public class ApplicationUser : IdentityUser
    {
        [MaxLength(100)]
        public string? FirstName { get; set; }

        [MaxLength(100)]
        public string? LastName { get; set; }

        public string DisplayName => string.Join(" ", new[] { FirstName?.Trim(), LastName?.Trim() }.Where(name => !string.IsNullOrEmpty(name)));

        public string ResolveCustomerName(string? name)
        {
            name = name?.Trim();
            return string.IsNullOrEmpty(name) || (name == UserName && name.StartsWith("customer-", StringComparison.Ordinal)
                && Guid.TryParseExact(name["customer-".Length..], "N", out _)) ? DisplayName : name;
        }

        [MaxLength(50)]
        public string Role { get; set; } = "User";

        public bool IsActive { get; set; } = true;

        public int TenantId { get; set; } = 1;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public DateTimeOffset? EmailVerifiedAtUtc { get; set; }
        public DateTimeOffset? MobileVerifiedAtUtc { get; set; }
    }
}
