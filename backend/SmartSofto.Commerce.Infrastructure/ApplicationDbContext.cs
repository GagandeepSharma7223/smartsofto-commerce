using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Domain.Models;
using SmartSofto.Commerce.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Infrastructure
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, Func<DeliveryPhoneKeyRing>? phoneKeys = null)
            : base(options)
        {
            DeliveryPhones = new(this, phoneKeys);
        }

        public DeliveryPhoneStorage DeliveryPhones { get; }
        public DbSet<DeliveryPhoneNonce> DeliveryPhoneNonces { get; set; }
        public DbSet<DeliveryPhoneKeyRegistration> DeliveryPhoneKeyRegistrations { get; set; }
        public DbSet<SupportTicket> SupportTickets { get; set; }
        public DbSet<SupportEntry> SupportEntries { get; set; }

        public DbSet<Product> Products { get; set; }
        public DbSet<StorefrontProductGroup> StorefrontProductGroups { get; set; }
        public DbSet<StorefrontCategory> StorefrontCategories { get; set; }
        public DbSet<ProductImage> ProductImages { get; set; }
        public DbSet<Client> Clients { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
        public DbSet<Sale> Sales { get; set; }
        public DbSet<SaleItem> SaleItems { get; set; }
        public DbSet<Plant> Plants { get; set; }
        public DbSet<Invoice> Invoices { get; set; }
        public DbSet<ClientAddress> ClientAddresses { get; set; }
        public DbSet<Tenant> Tenants { get; set; }
        public DbSet<DeliveryZone> DeliveryZones { get; set; }
        public DbSet<DeliveryZonePin> DeliveryZonePins { get; set; }
        public DbSet<InventoryTransaction> InventoryTransactions { get; set; }
        public DbSet<ClientAccountTransaction> ClientAccountTransactions { get; set; }
        public DbSet<OrderAdjustment> OrderAdjustments { get; set; }
        public DbSet<InvoicePaymentAllocation> InvoicePaymentAllocations { get; set; }
        public DbSet<ConsolidatedInvoiceOrder> ConsolidatedInvoiceOrders { get; set; }
        public DbSet<SellerProfile> SellerProfiles { get; set; }
        public DbSet<ManualRefund> ManualRefunds { get; set; }
        public DbSet<CheckoutRecoveryEvent> CheckoutRecoveryEvents { get; set; }
        public DbSet<RazorpayCheckout> RazorpayCheckouts { get; set; }
        public DbSet<RazorpayRefund> RazorpayRefunds { get; set; }
        public DbSet<StorefrontCoupon> StorefrontCoupons { get; set; }
        public DbSet<StorefrontPurchase> StorefrontPurchases { get; set; }
        public DbSet<StorefrontCouponException> StorefrontCouponExceptions { get; set; }
        public DbSet<CustomerContactChallenge> CustomerContactChallenges { get; set; }
        public DbSet<CustomerEmail> CustomerEmails { get; set; }
        public DbSet<LineCancellation> LineCancellations => Set<LineCancellation>();
        public DbSet<OrderHandover> OrderHandovers => Set<OrderHandover>();
        public DbSet<OrderOperation> OrderOperations { get; set; }
        public DbSet<OrderStatusChange> OrderStatusChanges { get; set; }
        public DbSet<OrderCancellation> OrderCancellations { get; set; }
        public DbSet<RazorpayRefundIntent> RazorpayRefundIntents { get; set; }

        internal async Task SaveAddressAsync(ClientAddress address, string? phone)
        {
            ClientAddresses.Add(address);
            await SaveChangesAsync();
            if (string.IsNullOrEmpty(phone)) return;
            DeliveryPhones.Set(address, phone);
            await SaveChangesAsync();
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            if (Database.IsNpgsql())
                builder.HasSequence<long>("InvoiceNumberSequence").HasMax(9_999_999_999_999L);
            builder.Entity<SupportTicket>(ticket =>
            {
                ticket.HasIndex(x => new { x.TenantId, x.RequestId }).IsUnique();
                ticket.HasIndex(x => new { x.TenantId, x.Status, x.UpdatedUtc });
                ticket.HasIndex(x => new { x.TenantId, x.OwnerId, x.UpdatedUtc });
                ticket.Property(x => x.OwnerId).HasMaxLength(450);
                ticket.Property(x => x.AssignedToId).HasMaxLength(450);
                ticket.Property(x => x.GuestEmail).HasMaxLength(254);
                ticket.Property(x => x.Version).IsConcurrencyToken();
                ticket.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
                ticket.HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<SupportEntry>(entry =>
            {
                entry.HasIndex(x => new { x.TicketId, x.RequestId }).IsUnique();
                entry.Property(x => x.ActorId).HasMaxLength(450);
                entry.Property(x => x.AssignedToId).HasMaxLength(450);
                entry.Property(x => x.Quantity).HasPrecision(18, 3);
                entry.HasOne<OrderItem>().WithMany().HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Restrict);
                entry.Property(x => x.Body).HasMaxLength(4000);
            });
            builder.Entity<DeliveryPhoneNonce>().HasKey(nonce => nonce.Nonce);
            builder.Entity<DeliveryPhoneNonce>().Property(nonce => nonce.Nonce).HasMaxLength(24);
            builder.Entity<DeliveryPhoneKeyRegistration>().HasKey(key => key.KeyId);
            builder.Entity<DeliveryPhoneKeyRegistration>().Property(key => key.KeyId).HasMaxLength(64);
            builder.Entity<DeliveryPhoneKeyRegistration>().Property(key => key.Fingerprint).HasMaxLength(64);
            builder.Entity<DeliveryPhoneKeyRegistration>().HasIndex(key => key.Fingerprint).IsUnique();
            builder.Entity<ClientAddress>().Property(address => address.UpdatedAt).IsConcurrencyToken();
            builder.Entity<ClientAddress>().Property(address => address.PhoneCiphertext).IsConcurrencyToken();
            builder.Entity<Order>().Property(order => order.ShippingPhoneCiphertext).IsConcurrencyToken();
            builder.Entity<RazorpayRefundIntent>(intent =>
            {
                intent.HasKey(x => new { x.TenantId, x.OrderId, x.Id });
                intent.HasIndex(x => x.Receipt).IsUnique();
                intent.HasIndex(x => x.ProviderRefundId).IsUnique();
                intent.HasIndex(x => new { x.TenantId, x.OrderId, x.CancellationId }).IsUnique();
                intent.HasIndex(x => x.CheckoutId).IsUnique().HasFilter("\"State\" IN (0, 1, 2, 3, 4)");
                intent.HasIndex(x => new { x.State, x.NextAttemptUtc });
                intent.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
                intent.HasOne<RazorpayCheckout>().WithMany().HasForeignKey(x => x.CheckoutId).OnDelete(DeleteBehavior.Restrict);
                intent.HasOne<OrderCancellation>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId, x.CancellationId })
                    .OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<ManualRefund>(refund =>
            {
                refund.Property(x => x.Amount).HasPrecision(18, 2);
                refund.HasIndex(x => new { x.TenantId, x.Reference }).IsUnique();
                refund.HasOne<Invoice>().WithMany().HasForeignKey(x => x.PaymentInvoiceId).OnDelete(DeleteBehavior.Restrict);
                refund.HasOne<OrderCancellation>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId, x.CancellationId })
                    .OnDelete(DeleteBehavior.Restrict);
                refund.ToTable(table => table.HasCheckConstraint("CK_ManualRefunds_Confirmed",
                    "\"Amount\" > 0 AND \"Method\" IN (1, 2, 3) AND length(trim(\"Reference\")) > 0"));
            });

            builder.Entity<OrderCancellation>(cancellation =>
            {
                cancellation.HasKey(x => new { x.TenantId, x.OrderId, x.Id });
                cancellation.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique().HasFilter("\"State\" IN (0, 1)");
                cancellation.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<LineCancellation>(e =>
            {
                e.HasIndex(x => new { x.TenantId, x.OrderId, x.RequestId, x.Action }).IsUnique();
                e.HasIndex(x => new { x.TenantId, x.OrderId, x.RefundId }).IsUnique();
                e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne<RazorpayRefundIntent>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId, x.RefundId }).OnDelete(DeleteBehavior.Restrict);
                e.Property(x => x.Quantity).HasPrecision(18, 3);
            });
            builder.Entity<OrderHandover>(h =>
            {
                h.HasIndex(x => new { x.TenantId, x.OrderId, x.RequestId }).IsUnique();
                h.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
                h.Property(x => x.ActualCost).HasPrecision(18, 2);
            });
            builder.Entity<OrderOperation>(operation =>
            {
                operation.HasIndex(x => new { x.TenantId, x.OrderId, x.RequestId }).IsUnique();
                operation.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
                operation.Property(x => x.Quantity).HasPrecision(18, 3);
            });
            builder.Entity<OrderStatusChange>(change =>
            {
                change.HasIndex(x => new { x.TenantId, x.OrderId });
                change.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<CustomerEmail>(email =>
            {
                email.Property(e => e.Id).HasMaxLength(200);
                email.Property(e => e.UserId).HasMaxLength(450);
                email.Property(e => e.RefundId).HasMaxLength(200);
                email.HasIndex(e => new { e.State, e.NextAttemptUtc });
                email.HasIndex(e => new { e.TenantId, e.InvoiceId }).IsUnique();
                email.HasOne<SupportTicket>().WithMany().HasForeignKey(e => e.SupportTicketId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<StorefrontCoupon>(coupon =>
            {
                coupon.Property(x => x.Code).HasMaxLength(40);
                coupon.Property(x => x.Value).HasPrecision(18, 2);
                coupon.Property(x => x.MinimumOrder).HasPrecision(18, 2);
                coupon.Property(x => x.MaximumDiscount).HasPrecision(18, 2);
                coupon.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
                coupon.HasAlternateKey(x => new { x.TenantId, x.Id });
            });
            builder.Entity<StorefrontPurchase>(purchase =>
            {
                purchase.Property(x => x.UserId).HasMaxLength(450);
                purchase.Property(x => x.ReleasedByUserId).HasMaxLength(450);
                purchase.Property(x => x.CouponCode).HasMaxLength(40);
                purchase.Property(x => x.EmailFingerprint).HasMaxLength(64);
                purchase.Property(x => x.MobileFingerprint).HasMaxLength(64);
                purchase.Property(x => x.HouseholdFingerprint).HasMaxLength(64);
                purchase.Property(x => x.DeliveryPhoneFingerprint).HasMaxLength(64);
                purchase.Property(x => x.Discount).HasPrecision(18, 2);
                purchase.HasIndex(x => x.CheckoutId).IsUnique();
                purchase.HasIndex(x => x.OrderId).IsUnique();
                purchase.HasIndex(x => new { x.TenantId, x.CouponId, x.State });
                purchase.HasIndex(x => new { x.TenantId, x.ClientId, x.State });
                purchase.HasIndex(x => new { x.TenantId, x.EmailFingerprint });
                purchase.HasIndex(x => new { x.TenantId, x.MobileFingerprint });
                purchase.HasIndex(x => new { x.TenantId, x.HouseholdFingerprint });
                purchase.HasOne<StorefrontCoupon>().WithMany().HasForeignKey(x => new { x.TenantId, x.CouponId })
                    .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<StorefrontCouponException>(exception =>
            {
                exception.Property(x => x.ApprovedByUserId).HasMaxLength(450);
                exception.Property(x => x.Reason).HasMaxLength(500);
                exception.HasIndex(x => new { x.TenantId, x.CouponId, x.ClientId });
                exception.HasOne<StorefrontCoupon>().WithMany().HasForeignKey(x => new { x.TenantId, x.CouponId })
                    .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<CustomerContactChallenge>(challenge =>
            {
                challenge.Property(x => x.Channel).HasMaxLength(10);
                challenge.Property(x => x.Destination).HasMaxLength(256);
                challenge.Property(x => x.NormalizedDestination).HasMaxLength(256);
                challenge.Property(x => x.UserId).HasMaxLength(450);
                challenge.Property(x => x.Version).IsConcurrencyToken();
                challenge.HasIndex(x => new { x.TenantId, x.UserId, x.Channel, x.CreatedAt });
                challenge.HasIndex(x => new { x.TenantId, x.Channel, x.NormalizedDestination, x.CreatedAt });
                challenge.HasIndex(x => new { x.TenantId, x.UserId, x.Channel }).IsUnique()
                    .HasFilter("\"ClosedAt\" IS NULL");
                challenge.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<Tenant>().Property(tenant => tenant.DeliveryZonesVersion).IsConcurrencyToken();
            builder.Entity<DeliveryZone>(zone =>
            {
                zone.Property(x => x.Name).IsRequired().HasMaxLength(100);
                zone.Property(x => x.MinimumOrder).HasPrecision(18, 2);
                zone.Property(x => x.DeliveryCharge).HasPrecision(18, 2);
                zone.Property(x => x.GstTreatment).HasMaxLength(16);
                zone.Property(x => x.ServiceGstRate).HasPrecision(5, 2);
                zone.Property(x => x.SacCode).HasMaxLength(6);
                zone.Property(x => x.FreeDeliveryThreshold).HasPrecision(18, 2);
                zone.HasAlternateKey(x => new { x.TenantId, x.Id });
                zone.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
                zone.ToTable(table => table.HasCheckConstraint("CK_DeliveryZones_Amounts",
                    "\"MinimumOrder\" >= 0 AND \"DeliveryCharge\" >= 0 AND (\"FreeDeliveryThreshold\" IS NULL OR \"FreeDeliveryThreshold\" >= 0)"));
            });
            builder.Entity<DeliveryZonePin>(pin =>
            {
                pin.HasKey(x => new { x.TenantId, x.PinCode });
                pin.Property(x => x.PinCode).HasMaxLength(6);
                pin.HasOne(x => x.Zone).WithMany(x => x.Pins)
                    .HasForeignKey(x => new { x.TenantId, x.DeliveryZoneId })
                    .HasPrincipalKey(x => new { x.TenantId, x.Id });
            });

            builder.Entity<RazorpayRefund>(refund =>
            {
                refund.Property(x => x.Id).HasMaxLength(64);
                refund.Property(x => x.PaymentId).HasMaxLength(64);
                refund.HasIndex(x => new { x.CheckoutId, x.PaymentId, x.Status });
                refund.HasOne(x => x.Checkout).WithMany().HasForeignKey(x => x.CheckoutId).OnDelete(DeleteBehavior.Restrict);
                refund.HasOne<Invoice>().WithMany().HasForeignKey(x => x.PaymentInvoiceId).OnDelete(DeleteBehavior.Restrict);
                refund.ToTable(table =>
                {
                    table.HasCheckConstraint("CK_RazorpayRefunds_PositiveAmount", "\"AmountPaise\" > 0");
                    table.HasCheckConstraint("CK_RazorpayRefunds_KnownStatus", "\"Status\" IN (0, 1, 2)");
                });
            });

            builder.Entity<CheckoutRecoveryEvent>(entry =>
            {
                entry.Property(x => x.ActorId).HasMaxLength(450);
                entry.Property(x => x.Action).HasMaxLength(32);
                entry.Property(x => x.Outcome).HasMaxLength(64);
                entry.HasOne<RazorpayCheckout>().WithMany().HasForeignKey(x => x.CheckoutId).OnDelete(DeleteBehavior.Restrict);
                entry.HasIndex(x => new { x.CheckoutId, x.Id });
                entry.HasIndex(x => x.CheckoutId).IsUnique().HasFilter("\"RequestedRefundPaise\" IS NOT NULL");
            });

            builder.Entity<RazorpayCheckout>(checkout =>
            {
                checkout.Property(x => x.UserId).HasMaxLength(450);
                checkout.Property(x => x.IdempotencyKey).HasMaxLength(64);
                checkout.Property(x => x.GatewayOrderId).HasMaxLength(64);
                checkout.Property(x => x.GatewayPaymentId).HasMaxLength(64);
                checkout.Property(x => x.LastFailedPaymentId).HasMaxLength(64);
                checkout.Property(x => x.Version).IsConcurrencyToken();
                checkout.HasIndex(x => new { x.TenantId, x.UserId, x.IdempotencyKey }).IsUnique();
                checkout.HasIndex(x => x.GatewayOrderId).IsUnique();
                checkout.HasIndex(x => x.GatewayPaymentId).IsUnique();
            });

            builder.Entity<ApplicationUser>(entity =>
            {
                // Recovery still looks up email globally, including pending accounts.
                entity.HasIndex(x => x.NormalizedEmail).IsUnique();
                entity.HasIndex(x => new { x.TenantId, x.PhoneNumber }).IsUnique()
                    .HasFilter("\"MobileVerifiedAtUtc\" IS NOT NULL");
                entity.Property(e => e.FirstName).HasMaxLength(100);
                entity.Property(e => e.LastName).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasIndex(e => new { e.UserName, e.TenantId }).IsUnique();
                entity.HasIndex(e => new { e.Email, e.TenantId }).IsUnique();
            });

            // Identity 10 initializes role stamps. Keep the historical seed values deterministic.
            builder.Entity<IdentityRole>().HasData(
                new IdentityRole
                {
                    Id = "4f5f94ce-2e49-4a8a-9e5f-2dfe2e1b6a01",
                    ConcurrencyStamp = null,
                    Name = "Admin",
                    NormalizedName = "ADMIN"
                },
                new IdentityRole
                {
                    Id = "e2b9a6d1-1cc2-4c6e-8a3e-6a8b1f73c7b5",
                    ConcurrencyStamp = null,
                    Name = "User",
                    NormalizedName = "USER"
                });

            builder.Entity<Product>(entity =>
            {
                entity.Property<string>("SkuKey").HasComputedColumnSql(
                    Database.IsNpgsql() ? "upper(btrim(\"SKU\") COLLATE \"C\")" : "upper(trim(\"SKU\"))", stored: true);
                entity.HasIndex("TenantId", "SkuKey").IsUnique();
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.Price).HasPrecision(18, 2);
                entity.Property(e => e.CostPrice).HasPrecision(18, 2);
                entity.Property(e => e.Quantity).HasPrecision(18, 3);
                entity.Property(e => e.ImageFileName).HasMaxLength(256);
                entity.Property(e => e.GstRate).HasPrecision(5, 2).HasDefaultValue(0m);
                entity.Property(e => e.HsnCode).HasMaxLength(20);
                entity.Property(e => e.IsLooseQuantity).HasDefaultValue(false);
                entity.Property(e => e.IsActive).HasDefaultValue(true);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);
            });

            builder.Entity<ProductImage>(entity =>
            {
                entity.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(x => new { x.ProductId, x.SortOrder });
                entity.HasIndex(x => x.ProductId).IsUnique().HasFilter("\"IsPrimary\" = TRUE");
            });

            builder.Entity<Client>(entity =>
            {
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.CompanyName).HasMaxLength(100);
                entity.Property(e => e.Gstin).HasMaxLength(20);
                entity.Property(e => e.Email).HasMaxLength(100);
                entity.Property(e => e.PhoneNumber).HasMaxLength(20);
                entity.Property(e => e.NormalizedPhone).HasMaxLength(32);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);
                entity.Property(e => e.BillingMode).HasColumnType("integer").HasDefaultValue(ClientBillingMode.PerOrder);
                entity.Property(e => e.BillingFrequency).HasColumnType("integer").HasDefaultValue(ClientBillingFrequency.Monthly);
                entity.ToTable(table =>
                {
                    table.HasCheckConstraint("CK_Clients_BillingDay", "\"BillingDay\" IS NULL OR (\"BillingDay\" >= 1 AND \"BillingDay\" <= 31)");
                    table.HasCheckConstraint("CK_Clients_PaymentTermsDays", "\"PaymentTermsDays\" IS NULL OR \"PaymentTermsDays\" >= 0");
                });
                entity.HasIndex(e => new { e.TenantId, e.NormalizedPhone }).IsUnique();
            });

            builder.Entity<Plant>(entity =>
            {
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.Address).HasMaxLength(200);
                entity.Property(e => e.City).HasMaxLength(100);
                entity.Property(e => e.State).HasMaxLength(100);
                entity.Property(e => e.PostalCode).HasMaxLength(20);
                entity.Property(e => e.Country).HasMaxLength(100);
                entity.Property(e => e.Phone).HasMaxLength(20);
                entity.Property(e => e.Email).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);
            });

            builder.Entity<Order>(entity =>
            {
                entity.Property(e => e.OrderNumber).IsRequired().HasMaxLength(50);
                entity.Property(e => e.Quantity).HasPrecision(18, 3);
                entity.Property(e => e.UnitPrice).HasPrecision(18, 2);
                entity.Property(e => e.TotalAmount).HasPrecision(18, 2);
                entity.Property(e => e.AmountPaid).HasPrecision(18, 2);
                entity.Property(e => e.AppliedCreditAmount).HasPrecision(18, 2);
                entity.Property(e => e.Status).IsRequired().HasMaxLength(50);
                entity.Property(e => e.ShippingName).HasMaxLength(100);
                entity.Property(e => e.ShippingPhone).HasMaxLength(20);
                entity.Property(e => e.ShippingAddressLine1).HasMaxLength(200);
                entity.Property(e => e.ShippingAddressLine2).HasMaxLength(200);
                entity.Property(e => e.ShippingCity).HasMaxLength(50);
                entity.Property(e => e.ShippingState).HasMaxLength(50);
                entity.Property(e => e.ShippingPostalCode).HasMaxLength(20);
                entity.Property(e => e.ShippingCountry).HasMaxLength(50);
                entity.Property(e => e.OrderDate).HasColumnType("date");
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasMany(e => e.Adjustments)
                    .WithOne(e => e.Order)
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<OrderItem>(entity =>
            {
                entity.Property(e => e.ProductName).HasMaxLength(100);
                entity.Property(e => e.Unit).HasColumnType("integer");
                entity.Property(e => e.Quantity).HasPrecision(18, 3);
                entity.Property(e => e.UnitPrice).HasPrecision(18, 2);
                entity.Property(e => e.DiscountAmount).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.HsnCode).HasMaxLength(20);
                entity.Property(e => e.GstRate).HasPrecision(5, 2).HasDefaultValue(0m);
                entity.Property(e => e.TaxableAmount).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.CgstAmount).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.SgstAmount).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.IgstAmount).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.LineTotal).HasPrecision(18, 2).HasDefaultValue(0m);
                entity.Property(e => e.TenantId).HasDefaultValue(1);
            });

            builder.Entity<Sale>(entity =>
            {
                entity.Property(e => e.TotalAmount).HasPrecision(18, 2);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);
            });

            builder.Entity<SaleItem>(entity =>
            {
                // keep defaults
            });

            builder.Entity<User>()
                .HasIndex(u => u.Username)
                .IsUnique();

            builder.Entity<User>()
                .HasIndex(u => u.Email)
                .IsUnique();

            builder.Entity<Client>()
                .HasIndex(c => c.Email)
                .IsUnique();

            builder.Entity<Order>()
                .HasOne(o => o.Client)
                .WithMany()
                .HasForeignKey(o => o.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Order>()
                .HasOne(o => o.Product)
                .WithMany()
                .HasForeignKey(o => o.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Invoice>(entity =>
            {
                entity.Property(e => e.InvoiceDate).HasColumnType("date");
                entity.Property(e => e.BillingPeriodStart).HasColumnType("date");
                entity.Property(e => e.BillingPeriodEnd).HasColumnType("date");
                entity.Property(e => e.DueDate).HasColumnType("date");
                entity.Property(e => e.IsBillingDocument).HasDefaultValue(true);
                entity.Property(e => e.BuyerBusinessName).HasMaxLength(100);
                entity.Property(e => e.BuyerGstin).HasMaxLength(20);
                entity.Property(e => e.CreatedUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasIndex(e => new { e.TenantId, e.SellerProfileId });
                entity.HasIndex(e => new { e.TenantId, e.ClientId, e.BillingPeriodStart, e.BillingPeriodEnd });
                entity.ToTable(table => table.HasCheckConstraint(
                    "CK_Invoices_BillingContext",
                    "(\"IsConsolidated\" = FALSE AND \"OrderId\" IS NOT NULL AND \"ClientId\" IS NULL) OR (\"IsConsolidated\" = TRUE AND \"OrderId\" IS NULL AND \"ClientId\" IS NOT NULL)"));
                entity.HasOne(e => e.SellerProfile)
                    .WithMany()
                    .HasForeignKey(e => e.SellerProfileId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Client)
                    .WithMany()
                    .HasForeignKey(e => e.ClientId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Invoice>()
                .HasOne(i => i.Order)
                .WithMany()
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ConsolidatedInvoiceOrder>(entity =>
            {
                entity.HasIndex(e => new { e.TenantId, e.OrderId }).IsUnique();
                entity.HasIndex(e => new { e.TenantId, e.InvoiceId });
                entity.HasOne(e => e.Invoice)
                    .WithMany()
                    .HasForeignKey(e => e.InvoiceId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Order)
                    .WithMany()
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Tenant)
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<ClientAddress>(entity =>
            {
                entity.Property(e => e.UserId).HasMaxLength(450);
                entity.Property(e => e.AddressLine1).HasMaxLength(200).IsRequired();
                entity.Property(e => e.AddressLine2).HasMaxLength(200);
                entity.Property(e => e.City).HasMaxLength(50).IsRequired();
                entity.Property(e => e.State).HasMaxLength(50).IsRequired();
                entity.Property(e => e.PostalCode).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Country).HasMaxLength(50);
                entity.Property(e => e.TenantId).HasDefaultValue(1);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.HasIndex(e => new { e.TenantId, e.UserId });
                entity.HasIndex(e => new { e.TenantId, e.ClientId });

                entity.HasOne<Client>()
                    .WithMany()
                    .HasForeignKey(e => e.ClientId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<StorefrontProductGroup>(entity =>
            {
                entity.HasAlternateKey(group => new { group.TenantId, group.Id });
                entity.HasOne<Tenant>().WithMany().HasForeignKey(group => group.TenantId).OnDelete(DeleteBehavior.Restrict);
                // Retain old values for unmapped groups and a reversible migration; never use them for eligibility.
                entity.Property<string?>("CategoryKey").HasMaxLength(40).IsRequired(false);
                entity.HasOne(group => group.StorefrontCategory).WithMany()
                    .HasForeignKey(group => new { group.TenantId, group.StorefrontCategoryId })
                    .HasPrincipalKey(category => new { category.TenantId, category.Id }).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<StorefrontCategory>(entity =>
            {
                entity.HasAlternateKey(category => new { category.TenantId, category.Id });
                entity.HasIndex(category => new { category.TenantId, category.Slug }).IsUnique();
                entity.HasOne<Tenant>().WithMany().HasForeignKey(category => category.TenantId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(category => category.RepresentativeProductGroup).WithMany()
                    .HasForeignKey(category => category.RepresentativeProductGroupId).OnDelete(DeleteBehavior.Restrict);
            });
            builder.Entity<Product>(entity =>
            {
                entity.HasOne(product => product.StorefrontProductGroup).WithMany()
                    .HasForeignKey(product => new { product.TenantId, product.StorefrontProductGroupId })
                    .HasPrincipalKey(group => new { group.TenantId, group.Id }).OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(product => new { product.TenantId, product.IsOnlineApproved, product.IsActive });
                entity.ToTable(table => table.HasCheckConstraint("CK_Products_OnlineGroup",
                    "NOT \"IsOnlineApproved\" OR \"StorefrontProductGroupId\" IS NOT NULL"));
            });
            builder.Entity<Tenant>().HasData(
                new Tenant
                {
                    Id = 1,
                    Code = "freshmooz",
                    Name = "FreshMooz",
                    PrimaryDomain = null,
                    SettingsJson = null,
                    IsActive = true
                });

            builder.Entity<SellerProfile>(entity =>
            {
                entity.Property(e => e.BusinessName).IsRequired().HasMaxLength(200);
                entity.Property(e => e.Gstin).IsRequired().HasMaxLength(20);
                entity.Property(e => e.Address).IsRequired().HasMaxLength(500);
                entity.Property(e => e.State).IsRequired().HasMaxLength(100);
                entity.Property(e => e.GstStateCode).IsRequired().HasMaxLength(2);
                entity.Property(e => e.AccountName).IsRequired().HasMaxLength(200);
                entity.Property(e => e.BankName).IsRequired().HasMaxLength(100);
                entity.Property(e => e.AccountNumber).IsRequired().HasMaxLength(50);
                entity.Property(e => e.IfscCode).IsRequired().HasMaxLength(20);
                entity.Property(e => e.AuthorizedSignatory).IsRequired().HasMaxLength(200);
                entity.Property(e => e.AdminUserId).IsRequired().HasMaxLength(450);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasIndex(e => new { e.TenantId, e.AdminUserId }).IsUnique();

                entity.HasOne<ApplicationUser>()
                    .WithMany()
                    .HasForeignKey(e => e.AdminUserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<Tenant>()
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);

            });

            builder.Entity<InventoryTransaction>(entity =>
            {
                entity.Property(e => e.QuantityDelta).HasPrecision(18, 3);
                entity.Property(e => e.Reason).IsRequired().HasMaxLength(50);
                entity.Property(e => e.ReferenceType).IsRequired().HasMaxLength(50);
                entity.Property(e => e.ReferenceId).HasMaxLength(100);
                entity.Property(e => e.Note).HasColumnType("text");
                entity.Property(e => e.EffectiveDate).HasColumnType("date");
                entity.Property(e => e.CreatedUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasIndex(e => new { e.TenantId, e.ProductId, e.CreatedUtc }).IsDescending(false, false, true);
                entity.HasIndex(e => new { e.TenantId, e.CreatedUtc }).IsDescending(false, true);

                entity.HasOne(e => e.Product)
                    .WithMany()
                    .HasForeignKey(e => e.ProductId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<ApplicationUser>()
                    .WithMany()
                    .HasForeignKey(e => e.CreatedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<Tenant>()
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<ClientAccountTransaction>(entity =>
            {
                entity.Property(e => e.Amount).HasPrecision(18, 2);
                entity.Property(e => e.ReferenceType).HasMaxLength(50).IsRequired();
                entity.Property(e => e.ReferenceId).HasMaxLength(100);
                entity.Property(e => e.ReferenceNumber).HasMaxLength(100);
                entity.Property(e => e.Note).HasColumnType("text");
                entity.Property(e => e.EffectiveDate).HasColumnType("date");
                entity.Property(e => e.CreatedUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasIndex(e => new { e.TenantId, e.ClientId, e.EffectiveDate });
                entity.HasIndex(e => new { e.TenantId, e.ClientId, e.CreatedUtc }).IsDescending(false, false, true);

                entity.HasOne(e => e.Client)
                    .WithMany()
                    .HasForeignKey(e => e.ClientId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<Tenant>()
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);
            });


            builder.Entity<OrderAdjustment>(entity =>
            {
                entity.Property(e => e.Amount).HasPrecision(18, 2);
                entity.Property(e => e.Type).HasColumnType("integer");
                entity.Property(e => e.Reason).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Note).HasColumnType("text");
                entity.Property(e => e.CreatedUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
                entity.Property(e => e.TenantId).HasDefaultValue(1);

                entity.HasIndex(e => new { e.TenantId, e.OrderId, e.CreatedUtc }).IsDescending(false, false, true);

                entity.HasOne(e => e.Order)
                    .WithMany(e => e.Adjustments)
                    .HasForeignKey(e => e.OrderId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(e => e.Invoice)
                    .WithMany()
                    .HasForeignKey(e => e.InvoiceId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<Tenant>()
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<FinancialOperation>(entity =>
            {
                entity.ToTable("FinancialOperations");
                entity.HasKey(e => new { e.TenantId, e.Id });
            });

            builder.Entity<InvoicePaymentAllocation>(entity =>
            {
                entity.Property(e => e.Amount).HasPrecision(18, 2);
                entity.Property(e => e.EffectiveDate).HasColumnType("date");
                entity.Property(e => e.CreatedUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");

                entity.ToTable(table =>
                {
                    table.HasCheckConstraint("CK_InvoicePaymentAllocations_Amount_Positive", "\"Amount\" > 0");
                    table.HasCheckConstraint(
                        "CK_InvoicePaymentAllocations_ExactlyOneSource",
                        "(\"SourceClientAccountTransactionId\" IS NOT NULL AND \"SourcePaymentInvoiceId\" IS NULL) OR (\"SourceClientAccountTransactionId\" IS NULL AND \"SourcePaymentInvoiceId\" IS NOT NULL)");
                    table.HasCheckConstraint(
                        "CK_InvoicePaymentAllocations_SourcePaymentNotTarget",
                        "\"SourcePaymentInvoiceId\" IS NULL OR \"SourcePaymentInvoiceId\" <> \"TargetInvoiceId\"");
                });

                entity.HasIndex(e => new { e.TenantId, e.TargetInvoiceId, e.EffectiveDate });
                entity.HasIndex(e => new { e.TenantId, e.SourceClientAccountTransactionId });
                entity.HasIndex(e => new { e.TenantId, e.SourcePaymentInvoiceId });
                entity.HasIndex(e => new { e.TargetInvoiceId, e.SourceClientAccountTransactionId })
                    .IsUnique()
                    .HasFilter("\"SourceClientAccountTransactionId\" IS NOT NULL");
                entity.HasIndex(e => new { e.TargetInvoiceId, e.SourcePaymentInvoiceId })
                    .IsUnique()
                    .HasFilter("\"SourcePaymentInvoiceId\" IS NOT NULL");

                entity.HasOne(e => e.Tenant)
                    .WithMany()
                    .HasForeignKey(e => e.TenantId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Client)
                    .WithMany()
                    .HasForeignKey(e => e.ClientId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.TargetInvoice)
                    .WithMany()
                    .HasForeignKey(e => e.TargetInvoiceId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.SourceClientAccountTransaction)
                    .WithMany()
                    .HasForeignKey(e => e.SourceClientAccountTransactionId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.SourcePaymentInvoice)
                    .WithMany()
                    .HasForeignKey(e => e.SourcePaymentInvoiceId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
        }
    }
}




