using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wardrobe.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddTodayPushReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TodayPushReminders",
                columns: table => new
                {
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriptionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Endpoint = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    P256dh = table.Column<string>(type: "character varying(88)", maxLength: 88, nullable: false),
                    Auth = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    MinuteOfDay = table.Column<int>(type: "integer", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NextDueUnixSeconds = table.Column<long>(type: "bigint", nullable: false),
                    LastHandledDay = table.Column<DateOnly>(type: "date", nullable: true),
                    LastTestUnixSeconds = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TodayPushReminders", x => x.DeviceId);
                    table.ForeignKey(
                        name: "FK_TodayPushReminders_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TodayPushReminders_NextDueUnixSeconds",
                table: "TodayPushReminders",
                column: "NextDueUnixSeconds");

            migrationBuilder.CreateIndex(
                name: "IX_TodayPushReminders_SubscriptionId",
                table: "TodayPushReminders",
                column: "SubscriptionId",
                unique: true);

            if (ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                migrationBuilder.Sql("""ALTER TABLE public."TodayPushReminders" ENABLE ROW LEVEL SECURITY;""");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TodayPushReminders");
        }
    }
}
