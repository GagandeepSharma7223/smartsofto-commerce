using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceNumberSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "InvoiceNumberSequence",
                maxValue: 9999999999999L);

            // Preserve issued references, including existing duplicates, and advance past the highest numeric INV.
            migrationBuilder.Sql("""
                DO $seed$
                BEGIN
                    LOCK TABLE "Invoices" IN SHARE ROW EXCLUSIVE MODE;
                    PERFORM setval('"InvoiceNumberSequence"',
                        COALESCE(MAX(CASE WHEN "InvoiceNumber" ~ '^INV[0-9]{1,13}$'
                            THEN substring("InvoiceNumber" FROM 4)::bigint END), 0) + 1, false)
                    FROM "Invoices";
                END $seed$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropSequence(
                name: "InvoiceNumberSequence");
        }
    }
}
