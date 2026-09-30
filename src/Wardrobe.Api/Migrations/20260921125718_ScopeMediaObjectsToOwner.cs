using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wardrobe.Api.Migrations
{
    /// <inheritdoc />
    public partial class ScopeMediaObjectsToOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_MediaObjects",
                table: "MediaObjects");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MediaObjects",
                table: "MediaObjects",
                columns: new[] { "OwnerId", "Sha256" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_MediaObjects",
                table: "MediaObjects");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MediaObjects",
                table: "MediaObjects",
                column: "Sha256");
        }
    }
}
