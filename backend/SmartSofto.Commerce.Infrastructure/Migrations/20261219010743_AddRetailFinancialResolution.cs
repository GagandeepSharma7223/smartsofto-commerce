using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRetailFinancialResolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IssuedPartiesJson",
                table: "Invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RequestedRefundPaise",
                table: "CheckoutRecoveryEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ManualRefunds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentInvoiceId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    RefundDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ConfirmedBy = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    ConfirmedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManualRefunds", x => x.Id);
                    table.CheckConstraint("CK_ManualRefunds_Confirmed", "\"Amount\" > 0 AND \"Method\" IN (1, 2, 3) AND length(trim(\"Reference\")) > 0");
                    table.ForeignKey(
                        name: "FK_ManualRefunds_Invoices_PaymentInvoiceId",
                        column: x => x.PaymentInvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ManualRefunds_OrderCancellations_TenantId_OrderId_Cancellat~",
                        columns: x => new { x.TenantId, x.OrderId, x.CancellationId },
                        principalTable: "OrderCancellations",
                        principalColumns: new[] { "TenantId", "OrderId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CheckoutRecoveryEvents_CheckoutId",
                table: "CheckoutRecoveryEvents",
                column: "CheckoutId",
                unique: true,
                filter: "\"RequestedRefundPaise\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ManualRefunds_PaymentInvoiceId",
                table: "ManualRefunds",
                column: "PaymentInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_ManualRefunds_TenantId_OrderId_CancellationId",
                table: "ManualRefunds",
                columns: new[] { "TenantId", "OrderId", "CancellationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ManualRefunds_TenantId_Reference",
                table: "ManualRefunds",
                columns: new[] { "TenantId", "Reference" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ManualRefunds");

            migrationBuilder.DropIndex(
                name: "IX_CheckoutRecoveryEvents_CheckoutId",
                table: "CheckoutRecoveryEvents");

            migrationBuilder.DropColumn(
                name: "IssuedPartiesJson",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "RequestedRefundPaise",
                table: "CheckoutRecoveryEvents");
        }
    }
}
