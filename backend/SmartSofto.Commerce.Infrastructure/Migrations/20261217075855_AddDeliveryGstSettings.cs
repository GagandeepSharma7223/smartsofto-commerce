using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryGstSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GstTreatment",
                table: "DeliveryZones",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SacCode",
                table: "DeliveryZones",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ServiceGstRate",
                table: "DeliveryZones",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GstTreatment",
                table: "DeliveryZones");

            migrationBuilder.DropColumn(
                name: "SacCode",
                table: "DeliveryZones");

            migrationBuilder.DropColumn(
                name: "ServiceGstRate",
                table: "DeliveryZones");
        }
    }
}
