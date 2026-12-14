using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRazorpayRefundReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RazorpayRefunds",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CheckoutId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PaymentInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    AmountPaise = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ObservedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RazorpayRefunds", x => x.Id);
                    table.CheckConstraint("CK_RazorpayRefunds_KnownStatus", "\"Status\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_RazorpayRefunds_PositiveAmount", "\"AmountPaise\" > 0");
                    table.ForeignKey(
                        name: "FK_RazorpayRefunds_Invoices_PaymentInvoiceId",
                        column: x => x.PaymentInvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RazorpayRefunds_RazorpayCheckouts_CheckoutId",
                        column: x => x.CheckoutId,
                        principalTable: "RazorpayCheckouts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefunds_CheckoutId_PaymentId_Status",
                table: "RazorpayRefunds",
                columns: new[] { "CheckoutId", "PaymentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefunds_PaymentInvoiceId",
                table: "RazorpayRefunds",
                column: "PaymentInvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RazorpayRefunds");
        }
    }
}
