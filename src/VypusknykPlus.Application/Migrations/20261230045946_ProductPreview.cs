using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class ProductPreview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PreviewCrop",
                table: "Products",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PreviewWide",
                table: "Products",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreviewCrop",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "PreviewWide",
                table: "Products");
        }
    }
}
