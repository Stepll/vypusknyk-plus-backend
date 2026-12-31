using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class OrderNumbersOfDigits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Orders made before 2027 were test ones, so their numbers could still be changed
            migrationBuilder.Sql("""
                UPDATE "Orders"
                SET "OrderNumber" = (1000 + floor(random() * 9000))::int || '-' || lpad(floor(random() * 10000)::int::text, 4, '0')
                WHERE "OrderNumber" LIKE 'VIP-%'
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
