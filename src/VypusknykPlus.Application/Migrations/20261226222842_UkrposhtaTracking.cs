using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class UkrposhtaTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TrackingNumber",
                table: "Orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // The postal form needs the town too, the checkout asked only for the postal code
            migrationBuilder.Sql(@"
                UPDATE ""DeliveryMethods""
                SET ""CheckoutFields"" = '[{""key"":""city"",""label"":""Населений пункт"",""type"":""input"",""required"":true,""isEnabled"":true,""optionsJson"":""""},'
                    || substr(""CheckoutFields"", 2)
                WHERE ""Slug"" = 'ukrposhta' AND ""CheckoutFields"" LIKE '[{%' AND ""CheckoutFields"" NOT LIKE '%""city""%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrackingNumber",
                table: "Orders");
        }
    }
}
