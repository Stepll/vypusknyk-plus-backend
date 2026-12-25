using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class AddParcelNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CustomerNotifiedAt",
                table: "OrderWaybills",
                type: "timestamp with time zone",
                nullable: true);

            // On by default for whoever already gets new orders, otherwise for every admin (0 is the Super Admin)
            migrationBuilder.Sql("""
                INSERT INTO "NotificationTriggerConfigs"
                    ("TriggerType", "EmailEnabled", "EmailRecipients", "TelegramEnabled", "TelegramUserIds", "TelegramGroupEnabled", "SystemEnabled", "SystemAdminIds")
                SELECT 'parcel_refused', COALESCE(o."EmailEnabled", FALSE), COALESCE(o."EmailRecipients", '[]'), FALSE, '[]', FALSE, TRUE,
                    CASE WHEN o."SystemEnabled" AND o."SystemAdminIds" <> '[]' THEN o."SystemAdminIds"
                         ELSE (SELECT '[' || string_agg(x.id::text, ',') || ']' FROM (SELECT 0 AS id UNION SELECT "Id" FROM "Admins" WHERE NOT "IsDeleted") x) END
                FROM (SELECT 1) one LEFT JOIN "NotificationTriggerConfigs" o ON o."TriggerType" = 'new_order'
                ON CONFLICT ("TriggerType") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "NotificationTriggerConfigs" WHERE "TriggerType" = 'parcel_refused';""");
            migrationBuilder.DropColumn(
                name: "CustomerNotifiedAt",
                table: "OrderWaybills");
        }
    }
}
