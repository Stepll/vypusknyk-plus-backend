using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class ProductAttributes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Attributes",
                table: "Products",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            // What the shop page used to show for the whole category, plus facts from the descriptions
            // of these products. Statements that contradicted a description are left out.
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Матеріал", "value": "Атлас"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Для кого", "value": "Випускникам 11 класу"}, {"name": "Подія", "value": "Випускний"}]'::jsonb WHERE "Id" = 1 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Синьо-жовтий"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Колір напису", "value": "Срібний або золотий"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Для кого", "value": "Випускникам 9 класу"}, {"name": "Стиль", "value": "Патріотичний"}]'::jsonb WHERE "Id" = 2 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Золотий"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Спосіб нанесення", "value": "Вишивка"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Для кого", "value": "Відмінникам"}]'::jsonb WHERE "Id" = 3 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Білий"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Колір напису", "value": "Чорний або кольоровий"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Подія", "value": "Шкільні урочистості"}, {"name": "Стиль", "value": "Класичний"}]'::jsonb WHERE "Id" = 4 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Червоний"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Для кого", "value": "Переможцям олімпіад і конкурсів"}, {"name": "Подія", "value": "Олімпіада, конкурс"}]'::jsonb WHERE "Id" = 5 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Фіолетовий"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Подія", "value": "Творчий захід, театральний фестиваль, мистецький конкурс"}]'::jsonb WHERE "Id" = 6 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Медаль на стрічці"}, {"name": "Матеріал", "value": "Цинковий сплав"}, {"name": "Покриття", "value": "Золото, срібло або бронза"}, {"name": "Діаметр", "value": "70 мм"}, {"name": "Спосіб нанесення", "value": "Лазерне гравіювання"}, {"name": "Ширина стрічки", "value": "10 мм"}, {"name": "Персоналізація", "value": "Ім''я, рік"}, {"name": "Для кого", "value": "Випускникам"}]'::jsonb WHERE "Id" = 7 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Медаль на стрічці"}, {"name": "Матеріал", "value": "Цинковий сплав"}, {"name": "Покриття", "value": "Золото або срібло"}, {"name": "Діаметр", "value": "70 мм"}, {"name": "Зображення", "value": "Книга та факел"}, {"name": "Спосіб нанесення", "value": "Лазерне гравіювання"}, {"name": "Ширина стрічки", "value": "10 мм"}, {"name": "Для кого", "value": "Відмінникам"}]'::jsonb WHERE "Id" = 8 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Медаль на стрічці"}, {"name": "Матеріал", "value": "Цинковий сплав"}, {"name": "Покриття", "value": "Золото, срібло або бронза"}, {"name": "Діаметр", "value": "70 мм"}, {"name": "Місце", "value": "I, II або III"}, {"name": "Спосіб нанесення", "value": "Лазерне гравіювання"}, {"name": "Ширина стрічки", "value": "10 мм"}, {"name": "Для кого", "value": "Переможцям олімпіад і змагань"}, {"name": "Подія", "value": "Олімпіада, змагання"}]'::jsonb WHERE "Id" = 9 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Грамота"}, {"name": "Формат", "value": "A4 (210 × 297 мм)"}, {"name": "Папір", "value": "Дизайнерський"}, {"name": "Щільність паперу", "value": "200 г/м²"}, {"name": "Спосіб друку", "value": "Кольоровий цифровий"}, {"name": "Персоналізація", "value": "Ім''я, клас, дата"}, {"name": "Для кого", "value": "Випускникам"}, {"name": "Подія", "value": "Випускний"}]'::jsonb WHERE "Id" = 10 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Диплом"}, {"name": "Формат", "value": "A4 (210 × 297 мм)"}, {"name": "Папір", "value": "Картон"}, {"name": "Спосіб друку", "value": "Кольоровий цифровий"}, {"name": "Оздоблення", "value": "Тиснення, стрічка"}, {"name": "Персоналізація", "value": "Ім''я, клас, дата"}]'::jsonb WHERE "Id" = 11 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Набір"}, {"name": "Склад набору", "value": "Стрічка, медаль і грамота для кожного учня"}, {"name": "Для кого", "value": "Випускному класу"}, {"name": "Подія", "value": "Випускний"}]'::jsonb WHERE "Id" = 12 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Вид виробу", "value": "Підвіска"}, {"name": "Матеріал", "value": "Метал"}, {"name": "Форма", "value": "Зірка"}, {"name": "Кріплення", "value": "До стрічки або рюкзака"}, {"name": "Спосіб нанесення", "value": "Гравіювання на замовлення"}, {"name": "Для кого", "value": "Випускникам"}]'::jsonb WHERE "Id" = 13 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Колір", "value": "Зелений"}, {"name": "Склад тканини", "value": "Поліестер 100%"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Подія", "value": "Екологічний захід, фестиваль"}]'::jsonb WHERE "Id" = 14 AND "Attributes" = '[]'::jsonb;""");
            migrationBuilder.Sql("""UPDATE "Products" SET "Attributes" = '[{"name": "Матеріал", "value": "Оксамит"}, {"name": "Колір", "value": "Чорний"}, {"name": "Ширина", "value": "10 см"}, {"name": "Довжина", "value": "90–110 см"}, {"name": "Колір напису", "value": "Золотий"}, {"name": "Персоналізація", "value": "Ім''я, клас, школа"}, {"name": "Подія", "value": "Урочистість, нагородження"}]'::jsonb WHERE "Id" = 15 AND "Attributes" = '[]'::jsonb;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Attributes",
                table: "Products");
        }
    }
}
