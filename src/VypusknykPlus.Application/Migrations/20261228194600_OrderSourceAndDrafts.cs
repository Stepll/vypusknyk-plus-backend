using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class OrderSourceAndDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDraft",
                table: "OrderStatuses",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "site");

            migrationBuilder.Sql("""
                INSERT INTO "OrderStatuses" ("Name", "Color", "SortOrder", "IsFinal", "IsActive", "IsDraft", "CreatedAt", "UpdatedAt", "IsDeleted")
                VALUES ('Чернетка від агента', '#94a3b8', 0, false, true, true, NOW(), NOW(), false);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Fails while there are drafts: without the status they would look like ordinary orders
            migrationBuilder.Sql("""DELETE FROM "OrderStatuses" WHERE "IsDraft";""");

            migrationBuilder.DropColumn(
                name: "IsDraft",
                table: "OrderStatuses");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Orders");
        }
    }
}
