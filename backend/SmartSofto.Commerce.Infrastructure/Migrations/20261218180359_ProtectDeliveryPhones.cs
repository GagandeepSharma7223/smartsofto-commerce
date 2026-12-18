using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProtectDeliveryPhones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ShippingPhoneCiphertext",
                table: "RazorpayCheckouts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShippingPhoneCiphertext",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneCiphertext",
                table: "ClientAddresses",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeliveryPhoneKeyRegistrations",
                columns: table => new
                {
                    KeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryPhoneKeyRegistrations", x => x.KeyId);
                });

            migrationBuilder.CreateTable(
                name: "DeliveryPhoneNonces",
                columns: table => new
                {
                    Nonce = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryPhoneNonces", x => x.Nonce);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryPhoneKeyRegistrations_Fingerprint",
                table: "DeliveryPhoneKeyRegistrations",
                column: "Fingerprint",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "DeliveryPhoneNonces") OR EXISTS
                        (SELECT 1 FROM pg_constraint WHERE conrelid = '"Orders"'::regclass AND conname = 'CK_Orders_DeliveryPhoneProtected') THEN
                        RAISE EXCEPTION 'Delivery phone encryption has been used. Preserve the schema and keys.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "DeliveryPhoneKeyRegistrations");

            migrationBuilder.DropTable(
                name: "DeliveryPhoneNonces");

            migrationBuilder.DropColumn(
                name: "ShippingPhoneCiphertext",
                table: "RazorpayCheckouts");

            migrationBuilder.DropColumn(
                name: "ShippingPhoneCiphertext",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PhoneCiphertext",
                table: "ClientAddresses");
        }
    }
}
