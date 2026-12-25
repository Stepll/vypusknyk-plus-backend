using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderWaybills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrderWaybills",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    DocumentRef = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    Number = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    DeliveryCost = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Afterpayment = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    EstimatedDelivery = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    StatusCode = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    StatusUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderWaybills", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderWaybills_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderWaybills_Number",
                table: "OrderWaybills",
                column: "Number");

            migrationBuilder.CreateIndex(
                name: "IX_OrderWaybills_OrderId",
                table: "OrderWaybills",
                column: "OrderId",
                unique: true);

            // Default sender branch. Settings are free text, so broken JSON must not stop the API from starting.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    UPDATE "DeliveryMethods"
                    SET "Settings" = (COALESCE(NULLIF("Settings", ''), '{}')::jsonb || '{"afterpayment":"money","sender":{"cityName":"м. Вінниця, Вінницька обл.","cityRef":"db5c88de-391c-11dd-90d9-001a92567626","warehouseRef":"b2c70fb7-f965-11e4-8a92-005056887b8d","warehouseName":"Відділення №36: просп. Коцюбинського, 4"}}'::jsonb)::text
                    WHERE "Slug" = 'nova-poshta' AND NOT COALESCE(NULLIF("Settings", ''), '{}')::jsonb ? 'sender';
                EXCEPTION WHEN others THEN
                    RAISE NOTICE 'Nova Poshta sender was not set: %', SQLERRM;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderWaybills");
        }
    }
}
