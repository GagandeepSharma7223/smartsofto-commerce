using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStorefrontCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CategoryKey",
                table: "StorefrontProductGroups",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40);

            migrationBuilder.AddColumn<int>(
                name: "StorefrontCategoryId",
                table: "StorefrontProductGroups",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StorefrontCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ShowOnHomepage = table.Column<bool>(type: "boolean", nullable: false),
                    RepresentativeProductGroupId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorefrontCategories", x => x.Id);
                    table.UniqueConstraint("AK_StorefrontCategories_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_StorefrontCategories_StorefrontProductGroups_Representative~",
                        column: x => x.RepresentativeProductGroupId,
                        principalTable: "StorefrontProductGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StorefrontCategories_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontProductGroups_TenantId_StorefrontCategoryId",
                table: "StorefrontProductGroups",
                columns: new[] { "TenantId", "StorefrontCategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontCategories_RepresentativeProductGroupId",
                table: "StorefrontCategories",
                column: "RepresentativeProductGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_StorefrontCategories_TenantId_Slug",
                table: "StorefrontCategories",
                columns: new[] { "TenantId", "Slug" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_StorefrontProductGroups_StorefrontCategories_TenantId_Store~",
                table: "StorefrontProductGroups",
                columns: new[] { "TenantId", "StorefrontCategoryId" },
                principalTable: "StorefrontCategories",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                INSERT INTO "StorefrontCategories" ("TenantId", "Name", "Slug", "SortOrder", "IsActive", "ShowOnHomepage")
                SELECT tenant."Id", seed.name, seed.slug, seed.sort_order, TRUE, TRUE
                FROM "Tenants" AS tenant
                CROSS JOIN (VALUES
                    ('Paneer', 'paneer', 10),
                    ('Ghee & Butter', 'ghee-butter', 20),
                    ('Khoya', 'khoya', 30),
                    ('Soya Chaap', 'soya-chaap', 40),
                    ('Jaggery', 'jaggery', 50)
                ) AS seed(name, slug, sort_order)
                WHERE tenant."Id" = 1 AND tenant."Code" = 'freshmooz';

                UPDATE "StorefrontProductGroups" AS product_group
                SET "StorefrontCategoryId" = category."Id"
                FROM "StorefrontCategories" AS category
                WHERE product_group."TenantId" = category."TenantId"
                  AND product_group."CategoryKey" = category."Slug";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StorefrontProductGroups_StorefrontCategories_TenantId_Store~",
                table: "StorefrontProductGroups");

            migrationBuilder.DropTable(
                name: "StorefrontCategories");

            migrationBuilder.DropIndex(
                name: "IX_StorefrontProductGroups_TenantId_StorefrontCategoryId",
                table: "StorefrontProductGroups");

            migrationBuilder.DropColumn(
                name: "StorefrontCategoryId",
                table: "StorefrontProductGroups");

            migrationBuilder.Sql("""
                UPDATE "StorefrontProductGroups" SET "CategoryKey" = 'other' WHERE "CategoryKey" IS NULL;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "CategoryKey",
                table: "StorefrontProductGroups",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40,
                oldNullable: true);
        }
    }
}
