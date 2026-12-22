using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhaseSix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $sku$
                BEGIN
                  IF EXISTS (SELECT 1 FROM "Products" WHERE "SKU" IS NULL OR
                      btrim("SKU") COLLATE "C" !~ '^[A-Za-z0-9][A-Za-z0-9 ._+/#-]{0,49}$')
                     OR EXISTS (SELECT 1 FROM "Products" GROUP BY "TenantId", upper(btrim("SKU") COLLATE "C") HAVING count(*) > 1)
                  THEN RAISE EXCEPTION 'SKU conflicts: run scripts/sku-preflight.sql and obtain owner-approved remediation';
                  END IF;
                END $sku$;
                """);
            migrationBuilder.AddColumn<string>(
                name: "SkuKey",
                table: "Products",
                type: "text",
                nullable: true,
                computedColumnSql: "upper(btrim(\"SKU\") COLLATE \"C\")",
                stored: true);

            migrationBuilder.CreateTable(
                name: "LineCancellations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    InvoiceId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RefundId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<string>(type: "text", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Seller = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    QuoteJson = table.Column<string>(type: "text", nullable: false),
                    Restocked = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineCancellations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LineCancellations_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineCancellations_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineCancellations_RazorpayRefundIntents_TenantId_OrderId_Re~",
                        columns: x => new { x.TenantId, x.OrderId, x.RefundId },
                        principalTable: "RazorpayRefundIntents",
                        principalColumns: new[] { "TenantId", "OrderId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrderHandovers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<string>(type: "text", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Method = table.Column<string>(type: "text", nullable: false),
                    ActualCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DetailsCiphertext = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderHandovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderHandovers_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_SkuKey",
                table: "Products",
                columns: new[] { "TenantId", "SkuKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineCancellations_InvoiceId",
                table: "LineCancellations",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_LineCancellations_OrderId",
                table: "LineCancellations",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_LineCancellations_TenantId_OrderId_RefundId",
                table: "LineCancellations",
                columns: new[] { "TenantId", "OrderId", "RefundId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineCancellations_TenantId_OrderId_RequestId_Action",
                table: "LineCancellations",
                columns: new[] { "TenantId", "OrderId", "RequestId", "Action" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderHandovers_OrderId",
                table: "OrderHandovers",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderHandovers_TenantId_OrderId_RequestId",
                table: "OrderHandovers",
                columns: new[] { "TenantId", "OrderId", "RequestId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LineCancellations");

            migrationBuilder.DropTable(
                name: "OrderHandovers");

            migrationBuilder.DropIndex(
                name: "IX_Products_TenantId_SkuKey",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "SkuKey",
                table: "Products");
        }
    }
}
