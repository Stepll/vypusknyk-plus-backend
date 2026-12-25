using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VypusknykPlus.Application.Data;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20260428200000_AddGuestUsers")]
    public partial class AddGuestUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // This migration used to have no [Migration] attribute, so EF never ran it and the
            // columns were added to existing databases by hand. Every step must tolerate that.
            migrationBuilder.Sql(@"
                ALTER TABLE ""Users"" ADD COLUMN IF NOT EXISTS ""IsGuest"" boolean NOT NULL DEFAULT false;
                ALTER TABLE ""Users"" ALTER COLUMN ""Email"" DROP NOT NULL;
                ALTER TABLE ""Users"" ALTER COLUMN ""PasswordHash"" DROP NOT NULL;

                DROP INDEX IF EXISTS ""IX_Users_Email"";
                CREATE UNIQUE INDEX ""IX_Users_Email"" ON ""Users"" (""Email"") WHERE ""Email"" IS NOT NULL;

                DO $$
                BEGIN
                    IF to_regclass('""IX_Users_Phone""') IS NULL THEN
                        IF EXISTS (SELECT 1 FROM ""Users"" WHERE ""Phone"" IS NOT NULL GROUP BY ""Phone"" HAVING count(*) > 1) THEN
                            RAISE WARNING 'IX_Users_Phone not created: duplicate phones in Users';
                        ELSE
                            CREATE UNIQUE INDEX ""IX_Users_Phone"" ON ""Users"" (""Phone"") WHERE ""Phone"" IS NOT NULL;
                        END IF;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Phone",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsGuest",
                table: "Users");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "character varying(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(256)",
                oldMaxLength: 256,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "character varying(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(256)",
                oldMaxLength: 256,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);
        }
    }
}
