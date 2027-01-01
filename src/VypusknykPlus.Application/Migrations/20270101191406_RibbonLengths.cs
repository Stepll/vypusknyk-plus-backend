using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class RibbonLengths : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 170 cm is for the 5th class, and these six are for graduates of the 9th and the 11th
            migrationBuilder.Sql("""
                UPDATE "Products" SET "UpdatedAt" = now(), "Description" = replace("Description", '9,6 × 170 см', '9,6 × 190 см'), "Attributes" = (
                    SELECT jsonb_agg(CASE WHEN a ->> 'name' = 'Довжина' THEN jsonb_set(a, '{value}', '"190 см"') ELSE a END ORDER BY n)
                    FROM jsonb_array_elements("Attributes") WITH ORDINALITY AS t (a, n))
                WHERE "Id" IN (85, 87, 88, 89, 90, 106) AND "Attributes" @> '[{"name": "Довжина", "value": "170 см"}]'
                """);

            migrationBuilder.Sql("""
                UPDATE "AppSettings" SET "Description" = 'Рахуємо разом усі стрічки замовлення з однієї тканини'
                WHERE "Key" IN ('price_ribbon_named_bulk_from', 'price_satin_bulk_from', 'price_satin_named_bulk_from') AND coalesce("Description", '') = '';
                UPDATE "InfoPages" SET "UpdatedAt" = now(), "Content" = replace("Content",
                    'а від {{price_satin_named_bulk_from}} штук {{price_satin_named_bulk}} грн.',
                    'а від {{price_satin_named_bulk_from}} штук {{price_satin_named_bulk}} грн.' || chr(10) || chr(10)
                        || 'Рахуємо разом усі стрічки замовлення з однієї тканини, навіть із різними написами: 12 «Випускниця» і 10 «Випускник» це 22 стрічки.')
                WHERE "Slug" = 'faq' AND "Content" NOT LIKE '%Рахуємо разом усі стрічки%'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
