using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStorefrontPromotions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreationStartedUtc",
                table: "RazorpayCheckouts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StorefrontCoupons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    FirstOrderOnly = table.Column<bool>(type: "boolean", nullable: false),
                    RestrictHousehold = table.Column<bool>(type: "boolean", nullable: false),
                    Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MinimumOrder = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MaximumDiscount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    StartsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CampaignLimit = table.Column<int>(type: "integer", nullable: true),
                    CustomerLimit = table.Column<int>(type: "integer", nullable: true),
                    DeliveryZoneId = table.Column<int>(type: "integer", nullable: true),
                    ProductGroupId = table.Column<int>(type: "integer", nullable: true),
                    CategoryId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorefrontCoupons", x => x.Id);
                    table.UniqueConstraint("AK_StorefrontCoupons_TenantId_Id", x => new { x.TenantId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "StorefrontCouponExceptions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    CouponId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    ApprovedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorefrontCouponExceptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StorefrontCouponExceptions_StorefrontCoupons_TenantId_Coupo~",
                        columns: x => new { x.TenantId, x.CouponId },
                        principalTable: "StorefrontCoupons",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StorefrontPurchases",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    CheckoutId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderId = table.Column<int>(type: "integer", nullable: true),
                    CouponId = table.Column<int>(type: "integer", nullable: true),
                    CouponCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ExceptionId = table.Column<long>(type: "bigint", nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReleasedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReleasedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    Discount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FreeDelivery = table.Column<bool>(type: "boolean", nullable: false),
                    Introductory = table.Column<bool>(type: "boolean", nullable: false),
                    HouseholdRestricted = table.Column<bool>(type: "boolean", nullable: false),
                    EmailFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    MobileFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    HouseholdFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorefrontPurchases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StorefrontPurchases_StorefrontCoupons_TenantId_CouponId",
                        columns: x => new { x.TenantId, x.CouponId },
                        principalTable: "StorefrontCoupons",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontCouponExceptions_TenantId_CouponId_ClientId",
                table: "StorefrontCouponExceptions",
                columns: new[] { "TenantId", "CouponId", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontCoupons_TenantId_Code",
                table: "StorefrontCoupons",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_CheckoutId",
                table: "StorefrontPurchases",
                column: "CheckoutId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_OrderId",
                table: "StorefrontPurchases",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_TenantId_ClientId_State",
                table: "StorefrontPurchases",
                columns: new[] { "TenantId", "ClientId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_TenantId_CouponId_State",
                table: "StorefrontPurchases",
                columns: new[] { "TenantId", "CouponId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_TenantId_EmailFingerprint",
                table: "StorefrontPurchases",
                columns: new[] { "TenantId", "EmailFingerprint" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_TenantId_HouseholdFingerprint",
                table: "StorefrontPurchases",
                columns: new[] { "TenantId", "HouseholdFingerprint" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontPurchases_TenantId_MobileFingerprint",
                table: "StorefrontPurchases",
                columns: new[] { "TenantId", "MobileFingerprint" });

            // A previous process may have contacted Razorpay even when GatewayOrderId is absent.
            migrationBuilder.Sql("""
                UPDATE "RazorpayCheckouts"
                SET "GatewayCreationStartedUtc" = "CreatedUtc";

                INSERT INTO "StorefrontPurchases" ("TenantId", "ClientId", "UserId", "CheckoutId", "OrderId", "State",
                    "CreatedUtc", "Discount", "FreeDelivery", "Introductory", "HouseholdRestricted")
                SELECT "TenantId", "ClientId", "UserId", "Id", "OrderId",
                    CASE WHEN "OrderId" IS NOT NULL THEN 2 ELSE 1 END,
                    "CreatedUtc", 0, FALSE, FALSE, FALSE
                FROM "RazorpayCheckouts"
                WHERE "OrderId" IS NOT NULL OR "GatewayPaymentId" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StorefrontCouponExceptions");

            migrationBuilder.DropTable(
                name: "StorefrontPurchases");

            migrationBuilder.DropTable(
                name: "StorefrontCoupons");

            migrationBuilder.DropColumn(
                name: "GatewayCreationStartedUtc",
                table: "RazorpayCheckouts");
        }
    }
}
