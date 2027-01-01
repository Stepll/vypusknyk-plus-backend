using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class EmblemPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "RibbonEmblems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // The bell stays first, the emblems of the workshop will stand after it, the 3D star is only for 3D print
            migrationBuilder.Sql("""
                UPDATE "RibbonEmblems" SET "Position" = CASE "SortOrder" WHEN 0 THEN 10 WHEN 5 THEN 900 ELSE 500 + "SortOrder" * 10 END
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RibbonEmblems_SortOrder",
                table: "RibbonEmblems",
                column: "SortOrder",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RibbonEmblems_SortOrder",
                table: "RibbonEmblems");

            migrationBuilder.DropColumn(
                name: "Position",
                table: "RibbonEmblems");
        }
    }
}
