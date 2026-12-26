using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class FreeDeliveryAndPrepayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SenderPays",
                table: "OrderWaybills",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "FreeDelivery",
                table: "Orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                -- The two prepayments replace cash on delivery, which stays in the list switched off
                INSERT INTO "PaymentMethods" ("Name", "Slug", "IsEnabled", "CreatedAt", "UpdatedAt", "IsDeleted")
                SELECT m.name, m.slug, true, now(), now(), false
                FROM (VALUES (1, 'Передоплата 50% на рахунок', 'prepay-50'), (2, 'Повна оплата 100% на рахунок', 'prepay-100')) AS m(n, name, slug)
                WHERE NOT EXISTS (SELECT 1 FROM "PaymentMethods" p WHERE p."Slug" = m.slug)
                ORDER BY m.n;

                UPDATE "PaymentMethods" SET "IsEnabled" = false, "UpdatedAt" = now() WHERE "Slug" = 'cod';

                -- Orders still in work were promised free delivery too
                UPDATE "Orders" o SET "FreeDelivery" = true
                FROM "AppSettings" a, "OrderStatuses" s
                WHERE a."Key" = 'free_delivery_threshold' AND s."Id" = o."StatusId" AND NOT s."IsFinal"
                  AND CASE WHEN a."Value" ~ '^[0-9]+$' THEN a."Value"::numeric > 0 AND o."Total" >= a."Value"::numeric ELSE false END
                  AND NOT EXISTS (SELECT 1 FROM "OrderWaybills" w WHERE w."OrderId" = o."Id");

                -- Texts: free delivery, prepayment, no urgent production. Edited passages are left as they are.
                UPDATE "InfoPages" SET
                    "Content" = regexp_replace(regexp_replace(replace("Content",
                        '3.3. Оплата здійснюється банківською карткою або безготівковим переказом.',
                        '3.3. Оплата здійснюється переказом на рахунок: передоплата 50% або повна оплата 100%.'),
                        '4\.2\. Термінове виготовлення — 2 робочі дні \(за умови замовлення до 14:00\)\.\s+4\.3\. ', '4.2. '),
                        'Вартість доставки оплачує замовник\.',
                        'Для замовлень від {{free_delivery_threshold}} грн доставка безкоштовна, для менших її оплачує замовник.'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'terms';

                UPDATE "InfoPages" SET
                    "Content" = regexp_replace(regexp_replace(replace(replace("Content",
                        '- Вартість доставки відповідно до тарифів Нової Пошти',
                        '- Безкоштовно для замовлень від {{free_delivery_threshold}} грн, для менших — за тарифами Нової Пошти'),
                        '- Вартість відповідно до тарифів Укрпошти',
                        '- Безкоштовно для замовлень від {{free_delivery_threshold}} грн, для менших — за тарифами Укрпошти'),
                        '\| Термінове \| 2 робочі дні \|\s+> Термінове виконання доступне при замовленні до \*\*14:00\*\* та може потребувати доплати\.\s+', E'\n'),
                        '### Безготівковий переказ\s+Оплата на рахунок ФОП \(для юридичних осіб та ФОП\)\. Реквізити надаємо на запит\.\s+### Накладений платіж\s+Оплата при отриманні у відділенні Нової Пошти \(може стягуватися комісія НП\)\.',
                        E'Оплата переказом на рахунок, на вибір:\n\n- **Передоплата 50%** від суми замовлення\n- **Повна оплата 100%**\n\nРеквізити надсилає менеджер після підтвердження замовлення.'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'delivery';

                UPDATE "PageContents" SET
                    "Data" = replace(replace(replace("Data"::jsonb::text,
                        ' робочих днів, термінове — 2 дні.', ' робочих днів.'),
                        '"note": "Термінове виконання доступне при замовленні до 14:00"', '"note": null'),
                        ' робочих днів, термінове замовлення — 2 дні. Беремо термінові замовлення навіть у пік сезону.', ' робочих днів.'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'about' AND "Data"::jsonb::text LIKE '%термінов%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SenderPays",
                table: "OrderWaybills");

            migrationBuilder.DropColumn(
                name: "FreeDelivery",
                table: "Orders");
        }
    }
}
