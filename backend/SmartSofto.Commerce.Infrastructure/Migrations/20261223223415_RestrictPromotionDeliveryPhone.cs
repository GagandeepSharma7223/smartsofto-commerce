using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RestrictPromotionDeliveryPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryPhoneFingerprint",
                table: "StorefrontPurchases",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RestrictDeliveryPhone",
                table: "StorefrontCoupons",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryPhoneFingerprint",
                table: "StorefrontPurchases");

            migrationBuilder.DropColumn(
                name: "RestrictDeliveryPhone",
                table: "StorefrontCoupons");
        }
    }
}
