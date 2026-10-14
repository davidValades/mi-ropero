using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wardrobe.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBrandCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrandResolutionJson",
                table: "SyncOperations",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BrandMigrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceRevision = table.Column<long>(type: "bigint", nullable: false),
                    ReportJson = table.Column<string>(type: "text", nullable: false),
                    BackupJson = table.Column<string>(type: "text", nullable: true),
                    BackupSha256 = table.Column<string>(type: "text", nullable: true),
                    Applied = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrandMigrations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Brands",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "text", nullable: false),
                    NormalizedKey = table.Column<string>(type: "text", nullable: false),
                    AliasesJson = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    MergedIntoId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Brands", x => new { x.OwnerId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "BrandKeys",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    NormalizedKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    BrandId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrandKeys", x => new { x.OwnerId, x.NormalizedKey });
                    table.ForeignKey(
                        name: "FK_BrandKeys_Brands_OwnerId_BrandId",
                        columns: x => new { x.OwnerId, x.BrandId },
                        principalTable: "Brands",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BrandKeys_OwnerId_BrandId",
                table: "BrandKeys",
                columns: new[] { "OwnerId", "BrandId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrandKeys");

            migrationBuilder.DropTable(
                name: "BrandMigrations");

            migrationBuilder.DropTable(
                name: "Brands");

            migrationBuilder.DropColumn(
                name: "BrandResolutionJson",
                table: "SyncOperations");
        }
    }
}
