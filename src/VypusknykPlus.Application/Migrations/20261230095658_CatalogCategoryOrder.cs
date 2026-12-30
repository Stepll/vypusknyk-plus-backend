using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class CatalogCategoryOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The catalog shows products in this order of categories. The rest already go after them
            migrationBuilder.Sql("""
                UPDATE "ProductCategories" c SET "Order" = v.ord
                FROM (VALUES ('Стрічки', 1), ('Значки', 2), ('Дзвоники', 3), ('Грамоти', 4), ('Медалі', 5)) AS v(name, ord)
                WHERE c."Name" = v.name;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The order there was before
            migrationBuilder.Sql("""
                UPDATE "ProductCategories" c SET "Order" = v.ord
                FROM (VALUES ('Медалі', 2), ('Грамоти', 3), ('Значки', 4), ('Дзвоники', 5)) AS v(name, ord)
                WHERE c."Name" = v.name;
                """);
        }
    }
}
