using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStorefrontProductGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOnlineApproved",
                table: "Products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PackLabel",
                table: "Products",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StorefrontProductGroupId",
                table: "Products",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StorefrontProductGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CategoryKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Ingredients = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Nutrition = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    StorageInstructions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    FeaturedRank = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorefrontProductGroups", x => x.Id);
                    table.UniqueConstraint("AK_StorefrontProductGroups_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_StorefrontProductGroups_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_IsOnlineApproved_IsActive",
                table: "Products",
                columns: new[] { "TenantId", "IsOnlineApproved", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_StorefrontProductGroupId",
                table: "Products",
                columns: new[] { "TenantId", "StorefrontProductGroupId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_OnlineGroup",
                table: "Products",
                sql: "NOT \"IsOnlineApproved\" OR \"StorefrontProductGroupId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_StorefrontProductGroups_TenantId_StorefrontProduct~",
                table: "Products",
                columns: new[] { "TenantId", "StorefrontProductGroupId" },
                principalTable: "StorefrontProductGroups",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_StorefrontProductGroups_TenantId_StorefrontProduct~",
                table: "Products");

            migrationBuilder.DropTable(
                name: "StorefrontProductGroups");

            migrationBuilder.DropIndex(
                name: "IX_Products_TenantId_IsOnlineApproved_IsActive",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_TenantId_StorefrontProductGroupId",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_OnlineGroup",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IsOnlineApproved",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "PackLabel",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "StorefrontProductGroupId",
                table: "Products");
        }
    }
}
