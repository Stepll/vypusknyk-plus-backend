using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class OrderPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrderPayments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    AdminName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderPayments_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderPayments_OrderId",
                table: "OrderPayments",
                column: "OrderId");

            migrationBuilder.Sql("""
                -- Test account: UA00 is never a real one, the shop warns not to pay to it.
                -- An empty table is filled by AppSettingSeeder instead.
                INSERT INTO "AppSettings" ("Key", "Value", "Type", "Group", "Label", "Description", "UpdatedAt")
                SELECT v.*, now()
                FROM (VALUES
                    ('payment_recipient', 'ТЕСТОВИЙ ОТРИМУВАЧ', 'string', 'payment', 'Отримувач', NULL),
                    ('payment_iban', 'UA000000000000000000000000000', 'string', 'payment', 'IBAN', 'Поки IBAN починається з UA00, покупець бачить попередження, що реквізити тестові'),
                    ('payment_tax_id', '0000000000', 'string', 'payment', 'ЄДРПОУ / ІПН', NULL),
                    ('payment_bank', 'Тестовий банк', 'string', 'payment', 'Банк', NULL)) AS v
                WHERE EXISTS (SELECT 1 FROM "AppSettings")
                ON CONFLICT DO NOTHING;

                UPDATE "PaymentMethods" SET "Name" = 'Передоплата 50%, решта при отриманні', "UpdatedAt" = now()
                WHERE "Slug" = 'prepay-50' AND "Name" = 'Передоплата 50% на рахунок';

                -- Edited passages are left as they are
                UPDATE "InfoPages" SET
                    "Content" = replace("Content",
                        'передоплата 50% або повна оплата 100%.',
                        'передоплата 50% (решта накладним платежем при отриманні) або повна оплата 100%.'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'terms';

                UPDATE "InfoPages" SET
                    "Content" = replace(regexp_replace("Content",
                        '(- \*\*Передоплата 50%\*\* від суми замовлення)(?=\s*\n)',
                        '\1, решта накладним платежем при отриманні (служба доставки бере комісію за переказ)'),
                        'Реквізити надсилає менеджер після підтвердження замовлення.',
                        'Реквізити ви побачите одразу після оформлення замовлення.'),
                    "UpdatedAt" = now()
                WHERE "Slug" = 'delivery';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderPayments");
        }
    }
}
