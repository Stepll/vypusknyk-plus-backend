using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class OrderAdClick : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AdClick",
                table: "Orders",
                type: "character varying(260)",
                maxLength: 260,
                nullable: true);

            // The policy now says that the shop remembers what brought a buyer
            migrationBuilder.Sql("""
                UPDATE "InfoPages" SET "UpdatedAt" = now(), "Content" = replace(replace(replace(replace("Content",
                    '- **Дані замовлення**: обрані товари, параметри персоналізації',
                    '- **Дані замовлення**: обрані товари, параметри персоналізації' || chr(10) || '- **Звідки ви прийшли**: назва сайту, який привів вас до нас (наприклад, Google або Instagram), а якщо ви натиснули на нашу рекламу в Google, ще й код цього натискання'),
                    '- Зв''язку з вами у разі питань щодо замовлення',
                    '- Зв''язку з вами у разі питань щодо замовлення' || chr(10) || '- Обліку, яка реклама і які сайти приводять покупців'),
                    'Наш сайт може використовувати файли cookie для покращення роботи сервісу. Ви можете вимкнути їх у налаштуваннях браузера.',
                    'Сайт може зберігати у вашому браузері файли cookie та інші дані, потрібні для його роботи: кошик, вхід в акаунт і те, звідки ви прийшли. Джерело й код натискання на рекламу зберігаються в браузері 30 днів і додаються до замовлення, якщо ви його оформите. Ви можете видалити ці дані в налаштуваннях браузера.'),
                    '*Дата набрання чинності: 22 квітня 2026 р.*',
                    '*Дата набрання чинності: 22 квітня 2026 р. Оновлено 31 грудня 2026 р.*')
                WHERE "Slug" = 'privacy'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AdClick",
                table: "Orders");
        }
    }
}
