using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class HomeFoundingYear : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Season2027 missed pages saved in the admin panel: their text is stored as \uXXXX, casting to jsonb decodes it
            migrationBuilder.Sql("""
                UPDATE "PageContents" SET "UpdatedAt" = now(), "Data" = jsonb_set("Data"::jsonb, '{stats}', (
                    SELECT jsonb_agg(CASE WHEN s ->> 'label' = 'років на ринку' THEN s || '{"value": 2003, "label": "рік заснування"}' ELSE s END ORDER BY n)
                    FROM jsonb_array_elements("Data"::jsonb -> 'stats') WITH ORDINALITY AS x(s, n)))::text
                WHERE "Slug" IN ('home', 'about') AND "Data"::jsonb::text LIKE '%"років на ринку"%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only data, nothing to undo
        }
    }
}
