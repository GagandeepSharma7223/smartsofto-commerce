using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddConsolidatedClientInvoicing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "Invoices",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<DateTime>(
                name: "BillingPeriodEnd",
                table: "Invoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BillingPeriodStart",
                table: "Invoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClientId",
                table: "Invoices",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DueDate",
                table: "Invoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsBillingDocument",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsConsolidated",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "BillingDay",
                table: "Clients",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingFrequency",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "BillingMode",
                table: "Clients",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "PaymentTermsDays",
                table: "Clients",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ConsolidatedInvoiceOrders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    InvoiceId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsolidatedInvoiceOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConsolidatedInvoiceOrders_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConsolidatedInvoiceOrders_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConsolidatedInvoiceOrders_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ClientId",
                table: "Invoices",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_TenantId_ClientId_BillingPeriodStart_BillingPeriod~",
                table: "Invoices",
                columns: new[] { "TenantId", "ClientId", "BillingPeriodStart", "BillingPeriodEnd" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invoices_BillingContext",
                table: "Invoices",
                sql: "(\"IsConsolidated\" = FALSE AND \"OrderId\" IS NOT NULL AND \"ClientId\" IS NULL) OR (\"IsConsolidated\" = TRUE AND \"OrderId\" IS NULL AND \"ClientId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_BillingDay",
                table: "Clients",
                sql: "\"BillingDay\" IS NULL OR (\"BillingDay\" >= 1 AND \"BillingDay\" <= 31)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_PaymentTermsDays",
                table: "Clients",
                sql: "\"PaymentTermsDays\" IS NULL OR \"PaymentTermsDays\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceOrders_InvoiceId",
                table: "ConsolidatedInvoiceOrders",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceOrders_OrderId",
                table: "ConsolidatedInvoiceOrders",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceOrders_TenantId_InvoiceId",
                table: "ConsolidatedInvoiceOrders",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceOrders_TenantId_OrderId",
                table: "ConsolidatedInvoiceOrders",
                columns: new[] { "TenantId", "OrderId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Clients_ClientId",
                table: "Invoices",
                column: "ClientId",
                principalTable: "Clients",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Clients_ClientId",
                table: "Invoices");

            migrationBuilder.DropTable(
                name: "ConsolidatedInvoiceOrders");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_ClientId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_TenantId_ClientId_BillingPeriodStart_BillingPeriod~",
                table: "Invoices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Invoices_BillingContext",
                table: "Invoices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_BillingDay",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_PaymentTermsDays",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "BillingPeriodEnd",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BillingPeriodStart",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "IsBillingDocument",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "IsConsolidated",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BillingDay",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "BillingFrequency",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "BillingMode",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "PaymentTermsDays",
                table: "Clients");

            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "Invoices",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
