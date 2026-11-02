using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wardrobe.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPasswordAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PasswordAccess",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LockedUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordAccess", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "PasswordAccess",
                columns: new[] { "Id", "FailedAttempts", "LockedUntilUtc", "PasswordHash", "Version" },
                values: new object[] { 1, 0, null, null, 0L });

            // These tables are served exclusively by the authenticated backend.
            // Existing installations inherited public Data API grants: close that
            // path before a password verifier is configured. Keep backend roles.
            foreach (var table in new[] { "PasswordAccess", "Owners", "Devices", "Sessions",
                "PasskeyCredentials", "Pairings", "PasskeyCeremonies", "RecoveryCodes",
                "EntityStates", "EntityHistory", "SyncOperations", "SyncRevisions", "MediaObjects",
                "__EFMigrationsHistory" })
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE public."{table}" ENABLE ROW LEVEL SECURITY;
                    REVOKE ALL ON public."{table}" FROM PUBLIC;
                    DO $guard$
                    BEGIN
                        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
                            REVOKE ALL ON public."{table}" FROM anon;
                        END IF;
                        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'authenticated') THEN
                            REVOKE ALL ON public."{table}" FROM authenticated;
                        END IF;
                    END
                    $guard$;
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Downgrading this feature must not reopen existing identity tables.
            migrationBuilder.DropTable(
                name: "PasswordAccess");
        }
    }
}
