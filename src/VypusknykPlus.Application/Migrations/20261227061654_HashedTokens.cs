using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class HashedTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Family",
                table: "RefreshTokens",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "RotatedAt",
                table: "RefreshTokens",
                type: "timestamp with time zone",
                nullable: true);

            // Buyers stay signed in and the links in sent letters keep working: TokenHash.Of gives the same value.
            // There is no way back from a hash, so after Down everybody signs in again.
            foreach (var table in new[] { "RefreshTokens", "PasswordResetTokens", "EmailVerificationTokens" })
                migrationBuilder.Sql($"""UPDATE "{table}" SET "Token" = encode(sha256(convert_to("Token", 'UTF8')), 'hex');""");
            migrationBuilder.Sql("""UPDATE "RefreshTokens" SET "Family" = 'old-' || "Id";""");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_Family",
                table: "RefreshTokens",
                column: "Family");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_Family",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "Family",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "RotatedAt",
                table: "RefreshTokens");
        }
    }
}
