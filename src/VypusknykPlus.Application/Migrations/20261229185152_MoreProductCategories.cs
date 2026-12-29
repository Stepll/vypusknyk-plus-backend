using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class MoreProductCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "Id",
                table: "ProductCategories",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint")
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            // Some rows were added with their own IDs, so the counters must start after them
            migrationBuilder.Sql("""
                SELECT setval(pg_get_serial_sequence('"ProductCategories"', 'Id'), GREATEST((SELECT MAX("Id") FROM "ProductCategories"), 1));
                SELECT setval(pg_get_serial_sequence('"ProductSubcategories"', 'Id'), GREATEST((SELECT MAX("Id") FROM "ProductSubcategories"), 1));
                """);

            // The list follows the groups of the warehouse. What already exists under the same name stays as it is
            migrationBuilder.Sql("""
                INSERT INTO "ProductCategories" ("Name", "Order")
                SELECT v.name, v.ord
                FROM (VALUES ('Значки', 4), ('Дзвоники', 5), ('Прапорці та прапори', 6), ('Кубки', 7)) AS v(name, ord)
                WHERE NOT EXISTS (SELECT 1 FROM "ProductCategories" c WHERE c."Name" = v.name)
                ORDER BY v.ord;

                UPDATE "ProductCategories" SET "Order" = 8 WHERE "Name" = 'Аксесуари' AND "Order" = 4;

                INSERT INTO "ProductSubcategories" ("CategoryId", "Name", "Order")
                SELECT c."Id", v.name, v.ord
                FROM (VALUES
                    ('Стрічки', 'Стрічки для 11 класу', 20),
                    ('Стрічки', 'Стрічки для 9 класу', 30),
                    ('Стрічки', 'Стрічки для початкової школи', 40),
                    ('Стрічки', 'Стрічки для дитячого садка', 50),
                    ('Стрічки', 'Стрічки для першокласників', 60),
                    ('Стрічки', 'Стрічки для вчителів', 70),
                    ('Стрічки', 'Стрічки для нагородження', 80),
                    ('Стрічки', 'Інші стрічки', 90),
                    ('Медалі', 'Медалі для випускників', 10),
                    ('Медалі', 'Медалі за навчання', 20),
                    ('Медалі', 'Медалі для олімпіад і змагань', 30),
                    ('Медалі', 'Медалі для дитячого садка', 40),
                    ('Медалі', 'Медалі для вчителів', 50),
                    ('Грамоти', 'Грамоти для випускників', 10),
                    ('Грамоти', 'Грамоти за навчання й конкурси', 20),
                    ('Грамоти', 'Дипломи', 30),
                    ('Грамоти', 'Подяки', 40),
                    ('Значки', 'Значки для випускників', 10),
                    ('Значки', 'Значки для вчителів', 20),
                    ('Дзвоники', 'Прості дзвоники', 10),
                    ('Дзвоники', 'Дзвоники з бантами', 20),
                    ('Дзвоники', 'Банти для дзвоників', 30),
                    ('Дзвоники', 'Великі дзвони', 40),
                    ('Прапорці та прапори', 'Прапорці', 10),
                    ('Прапорці та прапори', 'Великі прапори', 20),
                    ('Прапорці та прапори', 'Присоски для прапорців', 30),
                    ('Аксесуари', 'Набори для класу', 10),
                    ('Аксесуари', 'Підвіски', 20),
                    ('Аксесуари', 'Бутоньєрки', 30),
                    ('Аксесуари', 'Запрошення', 40)
                ) AS v(category, name, ord)
                JOIN "ProductCategories" c ON c."Name" = v.category
                WHERE NOT EXISTS (SELECT 1 FROM "ProductSubcategories" s WHERE s."CategoryId" = c."Id" AND s."Name" = v.name)
                ORDER BY c."Order", v.ord;

                UPDATE "ProductSubcategories" SET "Order" = 90 WHERE "Name" = 'Інші стрічки' AND "Order" = 10;
                """);

            // Only products that have no subcategory yet
            migrationBuilder.Sql("""
                UPDATE "Products" p SET "SubcategoryId" = s."Id", "UpdatedAt" = now()
                FROM (VALUES
                    ('Стрічка "Золотий випускник"', 'Стрічки для нагородження'),
                    ('Стрічка червона "Переможець"', 'Стрічки для нагородження'),
                    ('Стрічка біла "Класика"', 'Інші стрічки'),
                    ('Стрічка фіолетова "Творчість"', 'Інші стрічки'),
                    ('Стрічка зелена "Еко"', 'Інші стрічки'),
                    ('Стрічка чорна "Преміум"', 'Інші стрічки'),
                    ('Медаль "Випускник року"', 'Медалі для випускників'),
                    ('Медаль "За відмінне навчання"', 'Медалі за навчання'),
                    ('Медаль "Переможець олімпіади"', 'Медалі для олімпіад і змагань'),
                    ('Грамота "Випускник"', 'Грамоти для випускників'),
                    ('Диплом "З відзнакою"', 'Дипломи'),
                    ('Набір "Випускний під ключ"', 'Набори для класу'),
                    ('Підвіска "Зірка випускника"', 'Підвіски')
                ) AS v(product, subcategory)
                JOIN "ProductSubcategories" s ON s."Name" = v.subcategory
                WHERE p."Name" = v.product AND p."CategoryId" = s."CategoryId" AND p."SubcategoryId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The added rows stay: products may already use them
            migrationBuilder.AlterColumn<long>(
                name: "Id",
                table: "ProductCategories",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint")
                .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);
        }
    }
}
