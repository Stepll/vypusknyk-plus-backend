using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeUserPhones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Phones edited in the admin panel could be saved with spaces or without the prefix.
            // A number that would clash with another user is left as it is.
            migrationBuilder.Sql("""
                UPDATE "Users" SET "Phone" = NULL WHERE trim("Phone") = '';

                WITH cleaned AS (
                    SELECT "Id", '+380' || right(regexp_replace("Phone", '[\s()-]', '', 'g'), 9) AS phone
                    FROM "Users"
                    WHERE "Phone" !~ '^\+380[0-9]{9}$'
                      AND regexp_replace("Phone", '[\s()-]', '', 'g') ~ '^(\+?380|80|0)[0-9]{9}$'
                )
                UPDATE "Users" u SET "Phone" = c.phone
                FROM cleaned c
                WHERE u."Id" = c."Id"
                  AND NOT EXISTS (SELECT 1 FROM "Users" x WHERE x."Phone" = c.phone)
                  AND NOT EXISTS (SELECT 1 FROM cleaned o WHERE o.phone = c.phone AND o."Id" < c."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original spelling is not kept
        }
    }
}
