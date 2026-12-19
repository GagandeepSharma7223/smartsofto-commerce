using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SmartSofto.Commerce.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDairyOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PhoneCiphertext",
                table: "SupportTickets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrderItemId",
                table: "SupportEntries",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Quantity",
                table: "SupportEntries",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Allergens",
                table: "StorefrontProductGroups",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderOperations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Issue = table.Column<int>(type: "integer", nullable: true),
                    Next = table.Column<int>(type: "integer", nullable: true),
                    AttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RescheduledFor = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ContactOutcome = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Disposition = table.Column<int>(type: "integer", nullable: true),
                    ProductId = table.Column<int>(type: "integer", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ActorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderOperations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderOperations_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportEntries_OrderItemId",
                table: "SupportEntries",
                column: "OrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderOperations_OrderId",
                table: "OrderOperations",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderOperations_TenantId_OrderId_RequestId",
                table: "OrderOperations",
                columns: new[] { "TenantId", "OrderId", "RequestId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SupportEntries_OrderItems_OrderItemId",
                table: "SupportEntries",
                column: "OrderItemId",
                principalTable: "OrderItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupportEntries_OrderItems_OrderItemId",
                table: "SupportEntries");

            migrationBuilder.DropTable(
                name: "OrderOperations");

            migrationBuilder.DropIndex(
                name: "IX_SupportEntries_OrderItemId",
                table: "SupportEntries");

            migrationBuilder.DropColumn(
                name: "PhoneCiphertext",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "OrderItemId",
                table: "SupportEntries");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "SupportEntries");

            migrationBuilder.DropColumn(
                name: "Allergens",
                table: "StorefrontProductGroups");
        }
    }
}
