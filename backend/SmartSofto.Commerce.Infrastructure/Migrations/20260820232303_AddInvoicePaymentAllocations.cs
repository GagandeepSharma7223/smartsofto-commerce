using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoicePaymentAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvoicePaymentAllocations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    TargetInvoiceId = table.Column<int>(type: "integer", nullable: false),
                    SourceClientAccountTransactionId = table.Column<long>(type: "bigint", nullable: true),
                    SourcePaymentInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    EffectiveDate = table.Column<DateTime>(type: "date", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoicePaymentAllocations", x => x.Id);
                    table.CheckConstraint("CK_InvoicePaymentAllocations_Amount_Positive", "\"Amount\" > 0");
                    table.CheckConstraint("CK_InvoicePaymentAllocations_ExactlyOneSource", "(\"SourceClientAccountTransactionId\" IS NOT NULL AND \"SourcePaymentInvoiceId\" IS NULL) OR (\"SourceClientAccountTransactionId\" IS NULL AND \"SourcePaymentInvoiceId\" IS NOT NULL)");
                    table.CheckConstraint("CK_InvoicePaymentAllocations_SourcePaymentNotTarget", "\"SourcePaymentInvoiceId\" IS NULL OR \"SourcePaymentInvoiceId\" <> \"TargetInvoiceId\"");
                    table.ForeignKey(
                        name: "FK_InvoicePaymentAllocations_ClientAccountTransactions_SourceC~",
                        column: x => x.SourceClientAccountTransactionId,
                        principalTable: "ClientAccountTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoicePaymentAllocations_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoicePaymentAllocations_Invoices_SourcePaymentInvoiceId",
                        column: x => x.SourcePaymentInvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoicePaymentAllocations_Invoices_TargetInvoiceId",
                        column: x => x.TargetInvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoicePaymentAllocations_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_ClientId",
                table: "InvoicePaymentAllocations",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_SourceClientAccountTransactionId",
                table: "InvoicePaymentAllocations",
                column: "SourceClientAccountTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_SourcePaymentInvoiceId",
                table: "InvoicePaymentAllocations",
                column: "SourcePaymentInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_TargetInvoiceId_SourceClientAcco~",
                table: "InvoicePaymentAllocations",
                columns: new[] { "TargetInvoiceId", "SourceClientAccountTransactionId" },
                unique: true,
                filter: "\"SourceClientAccountTransactionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_TargetInvoiceId_SourcePaymentIn~",
                table: "InvoicePaymentAllocations",
                columns: new[] { "TargetInvoiceId", "SourcePaymentInvoiceId" },
                unique: true,
                filter: "\"SourcePaymentInvoiceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_TenantId_SourceClientAccountTrans~",
                table: "InvoicePaymentAllocations",
                columns: new[] { "TenantId", "SourceClientAccountTransactionId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_TenantId_SourcePaymentInvoiceId",
                table: "InvoicePaymentAllocations",
                columns: new[] { "TenantId", "SourcePaymentInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePaymentAllocations_TenantId_TargetInvoiceId_Effectiv~",
                table: "InvoicePaymentAllocations",
                columns: new[] { "TenantId", "TargetInvoiceId", "EffectiveDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InvoicePaymentAllocations");
        }
    }
}
