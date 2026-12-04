using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryZones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DeliveryZonesVersion",
                table: "Tenants",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "DeliveryPricingJson",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeliveryZones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    MinimumOrder = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DeliveryCharge = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FreeDeliveryThreshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryZones", x => x.Id);
                    table.UniqueConstraint("AK_DeliveryZones_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_DeliveryZones_Amounts", "\"MinimumOrder\" >= 0 AND \"DeliveryCharge\" >= 0 AND (\"FreeDeliveryThreshold\" IS NULL OR \"FreeDeliveryThreshold\" >= 0)");
                    table.ForeignKey(
                        name: "FK_DeliveryZones_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeliveryZonePins",
                columns: table => new
                {
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    PinCode = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    DeliveryZoneId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryZonePins", x => new { x.TenantId, x.PinCode });
                    table.ForeignKey(
                        name: "FK_DeliveryZonePins_DeliveryZones_TenantId_DeliveryZoneId",
                        columns: x => new { x.TenantId, x.DeliveryZoneId },
                        principalTable: "DeliveryZones",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryZonePins_TenantId_DeliveryZoneId",
                table: "DeliveryZonePins",
                columns: new[] { "TenantId", "DeliveryZoneId" });

            migrationBuilder.Sql("""
                WITH normalized AS (
                    SELECT tenant."Id" AS tenant_id,
                           regexp_replace(pin.value #>> '{}', '[[:space:]-]', '', 'g') AS pin_code
                    FROM "Tenants" AS tenant
                    CROSS JOIN LATERAL (
                        SELECT NULLIF(btrim(tenant."SettingsJson"), '')::jsonb -> 'deliveryPinCodes' AS pins
                    ) AS settings
                    CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(settings.pins) = 'array' THEN settings.pins ELSE '[]'::jsonb END
                    ) AS pin(value)
                    WHERE jsonb_typeof(pin.value) = 'string'
                ), serviceable AS (
                    SELECT DISTINCT tenant_id, pin_code FROM normalized WHERE pin_code ~ '^[0-9]{6}$'
                ), zones AS (
                    INSERT INTO "DeliveryZones" ("TenantId", "Name", "IsActive", "MinimumOrder", "DeliveryCharge")
                    SELECT DISTINCT tenant_id, 'Default delivery', TRUE, 0, 0 FROM serviceable
                    RETURNING "TenantId", "Id"
                )
                INSERT INTO "DeliveryZonePins" ("TenantId", "PinCode", "DeliveryZoneId")
                SELECT zones."TenantId", serviceable.pin_code, zones."Id"
                FROM zones JOIN serviceable ON serviceable.tenant_id = zones."TenantId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeliveryZonePins");

            migrationBuilder.DropTable(
                name: "DeliveryZones");

            migrationBuilder.DropColumn(
                name: "DeliveryZonesVersion",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "DeliveryPricingJson",
                table: "Orders");
        }
    }
}
