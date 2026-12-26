using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class Season2027 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Prices for 2027 and other decisions of 26-27.12.2026. Values changed in the admin panel since then stay.
            migrationBuilder.Sql("""
                INSERT INTO "AppSettings" ("Key", "Value", "Type", "Group", "Label", "Description", "UpdatedAt")
                SELECT v.key, v.value, 'number', 'prices', v.label, v.description, now()
                FROM (VALUES
                    ('price_ribbon', '60', 'Атласна стрічка', 'Друк фольгою чи плівкою, без імені'),
                    ('price_ribbon_3d', '65', 'Атласна з обʼємним написом', 'Без імені'),
                    ('price_ribbon_extra_text', '20', 'Школа або клас на атласній стрічці', 'Доплата, якщо немає імен'),
                    ('price_ribbon_named', '100', 'Іменна атласна', NULL),
                    ('price_ribbon_named_bulk', '80', 'Іменна атласна, гуртом', NULL),
                    ('price_ribbon_named_bulk_from', '20', 'Іменна атласна: гуртова ціна від, шт', NULL),
                    ('price_satin', '90', 'Сатинова стрічка', 'Без імені'),
                    ('price_satin_bulk', '70', 'Сатинова стрічка, гуртом', NULL),
                    ('price_satin_bulk_from', '20', 'Сатинова: гуртова ціна від, шт', NULL),
                    ('price_satin_named', '175', 'Іменна сатинова', NULL),
                    ('price_satin_named_bulk', '125', 'Іменна сатинова, гуртом', NULL),
                    ('price_satin_named_bulk_from', '10', 'Іменна сатинова: гуртова ціна від, шт', NULL)
                ) AS v(key, value, label, description)
                WHERE EXISTS (SELECT 1 FROM "AppSettings") AND NOT EXISTS (SELECT 1 FROM "AppSettings" a WHERE a."Key" = v.key);

                UPDATE "AppSettings" SET "Value" = '0', "Description" = 'У гривнях, 0 = без мінімальної суми', "UpdatedAt" = now()
                WHERE "Key" = 'min_order_amount' AND "Value" IN ('150', '500');

                -- The colour is already in the new ribbon prices
                UPDATE "RibbonColors" SET "PriceModifier" = 0, "UpdatedAt" = now() WHERE "Slug" = 'blue-yellow' AND "PriceModifier" = 10;

                -- Atlas ribbons cost 60 to 100
                UPDATE "Products" p SET "Price" = CASE WHEN p."Price" < 60 THEN 60 ELSE 100 END, "UpdatedAt" = now()
                FROM "ProductCategories" c
                WHERE c."Id" = p."CategoryId" AND c."Name" = 'Стрічки' AND NOT p."IsDeleted" AND (p."Price" < 60 OR p."Price" > 100)
                  AND p."Name" NOT ILIKE '%сатин%';

                -- The badge press makes 56, 58 and 73 mm; the base price is now 25
                INSERT INTO "BadgeSizes" ("Name", "Diameter", "PriceModifier", "IsActive", "SortOrder", "CreatedAt", "UpdatedAt", "IsDeleted")
                SELECT v.d || ' мм', v.d, 0, true, v.d, now(), now(), false FROM (VALUES (56), (58), (73)) AS v(d)
                WHERE EXISTS (SELECT 1 FROM "BadgeSizes") AND NOT EXISTS (SELECT 1 FROM "BadgeSizes" b WHERE b."Diameter" = v.d AND NOT b."IsDeleted");
                UPDATE "BadgeSizes" SET "IsActive" = "Diameter" IN (56, 58, 73), "SortOrder" = "Diameter", "UpdatedAt" = now(),
                    "PriceModifier" = CASE "Diameter" WHEN 56 THEN 0 WHEN 58 THEN 2 WHEN 73 THEN 4 ELSE "PriceModifier" END;

                -- Cash on delivery only for things without names, OrderService checks it
                UPDATE "PaymentMethods" SET "IsEnabled" = true, "UpdatedAt" = now() WHERE "Slug" = 'cod';

                UPDATE "PageContents" SET "UpdatedAt" = now(), "Data" = jsonb_set("Data"::jsonb, '{stats}', (
                    SELECT jsonb_agg(CASE WHEN s ->> 'label' = 'років на ринку' THEN s || '{"value": 2003, "label": "рік заснування"}' ELSE s END ORDER BY n)
                    FROM jsonb_array_elements("Data"::jsonb -> 'stats') WITH ORDINALITY AS x(s, n)))::text
                WHERE "Slug" IN ('home', 'about') AND "Data" LIKE '%років на ринку%';
                UPDATE "PageContents" SET "Data" = replace("Data", 'вже 8 років', 'з 2003 року') WHERE "Slug" = 'about';

                UPDATE "InfoPages" SET "Content" = replace(replace(replace(replace("Content",
                    'Оплата переказом на рахунок, на вибір:', 'На вибір:'),
                    '- **Повна оплата 100%**', '- **Повна оплата 100%** на рахунок' || chr(10) || '- **Накладний платіж** без передоплати, лише для виробів без імен'),
                    '- **Передоплата 50%** від суми замовлення, решта', '- **Передоплата 50%** на рахунок, решта'),
                    'Реквізити ви побачите одразу після оформлення замовлення.', 'Реквізити для передоплати ви побачите одразу після оформлення замовлення.'), "UpdatedAt" = now()
                WHERE "Slug" = 'delivery';

                UPDATE "InfoPages" SET "Content" = replace(replace("Content",
                    'та отримання передоплати.', 'та отримання передоплати, якщо її передбачає спосіб оплати.'),
                    'або повна оплата 100%.', 'або повна оплата 100%. Вироби без імен можна замовити без передоплати, накладним платежем.'), "UpdatedAt" = now()
                WHERE "Slug" = 'terms';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only data, nothing to undo
        }
    }
}
