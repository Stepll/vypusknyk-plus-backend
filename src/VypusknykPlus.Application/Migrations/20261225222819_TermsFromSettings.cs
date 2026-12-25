using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class TermsFromSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Pages promised 5 days and online payment, the shop settings say otherwise.
            // The shop fills {{production_days}} from the settings. Edited texts are left as they are.
            migrationBuilder.Sql("""
                UPDATE "InfoPages" SET
                    "Content" = regexp_replace(
                        replace(replace("Content",
                            'виготовлення — 5 робочих днів', 'виготовлення — {{production_days}} робочих днів'),
                            '| Стандартне | 5 робочих днів |', '| Стандартне | {{production_days}} робочих днів |'),
                        '### Банківська картка \(онлайн\)\s+Оплата через захищений платіжний шлюз карткою Visa або Mastercard\.\s+', ''),
                    "UpdatedAt" = now()
                WHERE "Slug" IN ('terms', 'delivery')
                  AND ("Content" LIKE '%виготовлення — 5 робочих днів%'
                    OR "Content" LIKE '%| Стандартне | 5 робочих днів |%'
                    OR "Content" LIKE '%### Банківська картка (онлайн)%');

                -- jsonb turns the \uXXXX codes of the seeder into letters
                UPDATE "PageContents" SET
                    "Data" = replace(replace("Data"::jsonb::text,
                        'замовлення — 5 робочих днів', 'замовлення — {{production_days}} робочих днів'),
                        'Стандарт — 5 днів', 'Стандарт — {{production_days}} робочих днів'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'about'
                  AND ("Data"::jsonb::text LIKE '%замовлення — 5 робочих днів%'
                    OR "Data"::jsonb::text LIKE '%Стандарт — 5 днів%');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old texts were wrong, so they are not restored
        }
    }
}
