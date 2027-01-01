using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VypusknykPlus.Application.Migrations
{
    /// <inheritdoc />
    public partial class CorelTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CorelNamedTemplateId",
                table: "Products",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CorelTemplateId",
                table: "Products",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CorelFiles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorelFiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CorelTemplates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FileId = table.Column<long>(type: "bigint", nullable: false),
                    ObjectIds = table.Column<long[]>(type: "bigint[]", nullable: false),
                    NameObjectId = table.Column<long>(type: "bigint", nullable: true),
                    ClassObjectId = table.Column<long>(type: "bigint", nullable: true),
                    SchoolObjectId = table.Column<long>(type: "bigint", nullable: true),
                    StorageKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorelTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CorelTemplates_CorelFiles_FileId",
                        column: x => x.FileId,
                        principalTable: "CorelFiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Products_CorelNamedTemplateId",
                table: "Products",
                column: "CorelNamedTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CorelTemplateId",
                table: "Products",
                column: "CorelTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_CorelTemplates_FileId",
                table: "CorelTemplates",
                column: "FileId");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_CorelTemplates_CorelNamedTemplateId",
                table: "Products",
                column: "CorelNamedTemplateId",
                principalTable: "CorelTemplates",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Products_CorelTemplates_CorelTemplateId",
                table: "Products",
                column: "CorelTemplateId",
                principalTable: "CorelTemplates",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_CorelTemplates_CorelNamedTemplateId",
                table: "Products");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_CorelTemplates_CorelTemplateId",
                table: "Products");

            migrationBuilder.DropTable(
                name: "CorelTemplates");

            migrationBuilder.DropTable(
                name: "CorelFiles");

            migrationBuilder.DropIndex(
                name: "IX_Products_CorelNamedTemplateId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CorelTemplateId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "CorelNamedTemplateId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "CorelTemplateId",
                table: "Products");
        }
    }
}
