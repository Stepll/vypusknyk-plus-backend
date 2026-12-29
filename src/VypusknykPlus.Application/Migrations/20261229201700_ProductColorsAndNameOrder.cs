using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class ProductColorsAndNameOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Products",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                collation: "uk-x-icu",
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            // The shop used to guess the colour of a ribbon by its name. Now it is always in the product
            migrationBuilder.Sql("""
                UPDATE "Products" p SET "Color" = c.color
                FROM (VALUES ('синьо-жовт', 'blue-yellow'), ('корал', 'coral'), ('червон', 'red'), ('фіолет', 'purple'),
                             ('золот', 'gold'), ('зелен', 'green'), ('чорн', 'black'), ('біл', 'white')) AS c(part, color)
                WHERE p."Color" IS NULL AND lower(p."Name") LIKE '%' || c.part || '%'
                  AND p."CategoryId" IN (SELECT "Id" FROM "ProductCategories" WHERE "Name" = 'Стрічки')
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Products",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldCollation: "uk-x-icu");
        }
    }
}
