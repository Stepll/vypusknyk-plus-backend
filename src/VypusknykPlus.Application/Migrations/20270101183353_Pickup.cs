using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class Pickup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The first two methods were added with their ids, so the counter may be behind them
            migrationBuilder.Sql("""
                SELECT setval(pg_get_serial_sequence('"DeliveryMethods"', 'Id'), (SELECT max("Id") FROM "DeliveryMethods")) WHERE EXISTS (SELECT 1 FROM "DeliveryMethods");
                INSERT INTO "DeliveryMethods" ("Name", "Slug", "IsEnabled", "Settings", "CheckoutFields", "CreatedAt", "UpdatedAt", "IsDeleted")
                SELECT 'Самовивіз у Вінниці', 'pickup', true, '{}', '[]', now(), now(), false
                WHERE NOT EXISTS (SELECT 1 FROM "DeliveryMethods" WHERE "Slug" = 'pickup');

                INSERT INTO "AppSettings" ("Key", "Value", "Type", "Group", "Label", "Description", "UpdatedAt")
                SELECT 'pickup_place', '', 'string', 'orders', 'Самовивіз: адреса й години',
                    'Вулиця, будинок, дні й години. Бачить лише покупець, який замовив із самовивозом. Поки порожньо, пишемо «адресу й час повідомить менеджер»', now()
                WHERE EXISTS (SELECT 1 FROM "AppSettings")
                ON CONFLICT DO NOTHING;
                """);

            migrationBuilder.Sql("""
                UPDATE "InfoPages" SET "UpdatedAt" = now(), "Content" = replace("Content",
                    'Самовивіз за попередньою домовленістю. Уточнюйте адресу у менеджера.',
                    'Замовлення можна забрати самому у Вінниці, безкоштовно. Оберіть «Самовивіз у Вінниці», коли оформлюєте замовлення. Адресу й години покажемо на сторінці замовлення, а коли воно буде готове, повідомимо вас.')
                WHERE "Slug" = 'delivery';
                UPDATE "InfoPages" SET "UpdatedAt" = now(), "Content" = replace("Content",
                    '### Як оплатити замовлення?',
                    '### Чи можна забрати замовлення самому?' || chr(10) || chr(10)
                        || 'Так, у Вінниці, це безкоштовно. Оберіть «Самовивіз у Вінниці», коли оформлюєте замовлення. Адресу й години побачите в самому замовленні. Коли воно буде готове, повідомимо вас.'
                        || chr(10) || chr(10) || '### Як оплатити замовлення?')
                WHERE "Slug" = 'faq' AND "Content" NOT LIKE '%забрати замовлення самому%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "DeliveryMethods" SET "IsEnabled" = false WHERE "Slug" = 'pickup';
                DELETE FROM "AppSettings" WHERE "Key" = 'pickup_place';
                """);
        }
    }
}
