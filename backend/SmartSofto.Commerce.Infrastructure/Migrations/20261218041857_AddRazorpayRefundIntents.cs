using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRazorpayRefundIntents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RazorpayRefundIntents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    CheckoutId = table.Column<Guid>(type: "uuid", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaymentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Receipt = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RequestedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RequestedPaise = table.Column<long>(type: "bigint", nullable: true),
                    AmountPaise = table.Column<long>(type: "bigint", nullable: true),
                    RequestJson = table.Column<string>(type: "text", nullable: true),
                    ProviderRefundId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    NextAttemptUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FirstSubmittedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastCheckedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RazorpayRefundIntents", x => new { x.TenantId, x.OrderId, x.Id });
                    table.ForeignKey(
                        name: "FK_RazorpayRefundIntents_OrderCancellations_TenantId_OrderId_C~",
                        columns: x => new { x.TenantId, x.OrderId, x.CancellationId },
                        principalTable: "OrderCancellations",
                        principalColumns: new[] { "TenantId", "OrderId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RazorpayRefundIntents_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RazorpayRefundIntents_RazorpayCheckouts_CheckoutId",
                        column: x => x.CheckoutId,
                        principalTable: "RazorpayCheckouts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_CheckoutId",
                table: "RazorpayRefundIntents",
                column: "CheckoutId",
                unique: true,
                filter: "\"State\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_OrderId",
                table: "RazorpayRefundIntents",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_ProviderRefundId",
                table: "RazorpayRefundIntents",
                column: "ProviderRefundId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_Receipt",
                table: "RazorpayRefundIntents",
                column: "Receipt",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_State_NextAttemptUtc",
                table: "RazorpayRefundIntents",
                columns: new[] { "State", "NextAttemptUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_RazorpayRefundIntents_TenantId_OrderId_CancellationId",
                table: "RazorpayRefundIntents",
                columns: new[] { "TenantId", "OrderId", "CancellationId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RazorpayRefundIntents");
        }
    }
}
