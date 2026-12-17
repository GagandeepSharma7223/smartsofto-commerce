using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExtendCustomerEmailOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FullyRefunded",
                table: "CustomerEmails",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "InvoiceId",
                table: "CustomerEmails",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "CustomerEmails",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrderId",
                table: "CustomerEmails",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundId",
                table: "CustomerEmails",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerEmails_TenantId_InvoiceId",
                table: "CustomerEmails",
                columns: new[] { "TenantId", "InvoiceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CustomerEmails_TenantId_InvoiceId",
                table: "CustomerEmails");

            migrationBuilder.DropColumn(
                name: "FullyRefunded",
                table: "CustomerEmails");

            migrationBuilder.DropColumn(
                name: "InvoiceId",
                table: "CustomerEmails");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "CustomerEmails");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "CustomerEmails");

            migrationBuilder.DropColumn(
                name: "RefundId",
                table: "CustomerEmails");
        }
    }
}
