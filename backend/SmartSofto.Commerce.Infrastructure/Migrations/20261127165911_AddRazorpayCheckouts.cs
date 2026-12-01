using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRazorpayCheckouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RazorpayCheckouts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestJson = table.Column<string>(type: "text", nullable: false),
                    PricingJson = table.Column<string>(type: "text", nullable: false),
                    AmountPaise = table.Column<long>(type: "bigint", nullable: false),
                    GatewayOrderId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    GatewayPaymentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastFailedPaymentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OrderId = table.Column<int>(type: "integer", nullable: true),
                    InvoiceId = table.Column<int>(type: "integer", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RazorpayCheckouts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayCheckouts_GatewayOrderId",
                table: "RazorpayCheckouts",
                column: "GatewayOrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayCheckouts_GatewayPaymentId",
                table: "RazorpayCheckouts",
                column: "GatewayPaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayCheckouts_TenantId_UserId_IdempotencyKey",
                table: "RazorpayCheckouts",
                columns: new[] { "TenantId", "UserId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RazorpayCheckouts");
        }
    }
}
