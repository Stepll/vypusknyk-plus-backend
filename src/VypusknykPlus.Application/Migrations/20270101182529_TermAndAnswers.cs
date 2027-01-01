using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class TermAndAnswers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Products",
                keyColumn: "Id",
                keyValue: 1L,
                column: "Description",
                value: "Класична атласна стрічка з індивідуальним написом. Ширина 10 см, довжина 190 см.");

            // The composition of the fabric isn't known for sure, and a ribbon for graduates is 190 cm long
            migrationBuilder.Sql("""
                UPDATE "Products" SET "UpdatedAt" = now(), "Attributes" = (
                    SELECT jsonb_agg(CASE WHEN a ->> 'name' = 'Довжина' THEN jsonb_set(a, '{value}', '"190 см"') ELSE a END ORDER BY n)
                    FROM jsonb_array_elements("Attributes") WITH ORDINALITY AS t (a, n) WHERE a ->> 'name' <> 'Склад тканини')
                WHERE "Id" = 1 AND "Attributes" @> '[{"name": "Довжина", "value": "90–110 см"}]'
                """);

            // From one day, about five in the season. What has been changed in the panel by hand stays
            migrationBuilder.Sql("""
                INSERT INTO "AppSettings" ("Key", "Value", "Type", "Group", "Label", "Description", "UpdatedAt")
                SELECT 'production_days_from', '1', 'number', 'orders', 'Термін виготовлення, від', 'Робочих днів, коли роботи мало', now()
                WHERE EXISTS (SELECT 1 FROM "AppSettings")
                ON CONFLICT DO NOTHING;
                UPDATE "AppSettings" SET "Value" = '5', "UpdatedAt" = now() WHERE ("Key", "Value") IN (('production_days', '7'), ('production_days_peak', '14'));
                UPDATE "AppSettings" SET "Label" = 'Термін виготовлення, до', "Description" = 'Робочих днів, коли роботи багато. На сайті буде «від–до», наприклад 1–5'
                WHERE "Key" = 'production_days';
                UPDATE "AppSettings" SET "Label" = 'Термін виготовлення в сезон', "Description" = 'Робочих днів. Показується замість «від–до», коли ввімкнено режим сезонного навантаження'
                WHERE "Key" = 'production_days_peak';
                """);

            migrationBuilder.Sql("""
                UPDATE "InfoPages" SET "UpdatedAt" = now(), "Content" = replace(replace("Content",
                    'Звичайний строк: {{production_days}} робочих днів після підтвердження замовлення та оплати. Часто встигаємо швидше. Ще 1–2 дні зазвичай їде Нова Пошта, 2–5 робочих днів Укрпошта.',
                    '{{production_days}} робочих днів після підтвердження замовлення та оплати. Коли роботи мало, встигаємо за день, у сезон потрібно близько {{production_days_peak}} робочих днів. Ще 1–2 дні зазвичай їде Нова Пошта, 2–5 робочих днів Укрпошта.'
                        || chr(10) || chr(10) || 'Іменні стрічки, за які надійшла передоплата, робимо першими.'),
                    'Відлік строку починається з моменту підтвердження замовлення та зарахування оплати.',
                    'Відлік строку починається з моменту підтвердження замовлення та зарахування оплати. Іменні стрічки, за які надійшла передоплата, робимо першими.')
                WHERE "Slug" IN ('faq', 'delivery')
                """);

            migrationBuilder.Sql("""
                UPDATE "PageContents" SET "UpdatedAt" = now(), "Data" = replace(replace("Data",
                    'https://instagram.com/vypusknyk.plus', 'https://www.instagram.com/vypusk_org/'), '@vypusknyk.plus', '@vypusk_org')
                WHERE "Data" LIKE '%vypusknyk.plus%'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Products",
                keyColumn: "Id",
                keyValue: 1L,
                column: "Description",
                value: "Класична атласна стрічка з індивідуальним написом. Матеріал — поліестер 100%, ширина 10 см.");
        }
    }
}
