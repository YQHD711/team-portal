using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamPortal.Migrations
{
    /// <inheritdoc />
    public partial class AddDeviceActionSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OccurredAt",
                table: "DeviceTelemetries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestId",
                table: "DeviceTelemetries",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeviceActionRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DeviceId = table.Column<int>(type: "INTEGER", nullable: false),
                    RequestId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    BatteryCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    StudentNo = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    StatusCode = table.Column<int>(type: "INTEGER", nullable: false),
                    ResponseJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceActionRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeviceActionRequests_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeviceTelemetries_DeviceId_RequestId",
                table: "DeviceTelemetries",
                columns: new[] { "DeviceId", "RequestId" },
                unique: true,
                filter: "\"RequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceActionRequests_CreatedAt",
                table: "DeviceActionRequests",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceActionRequests_DeviceId_RequestId",
                table: "DeviceActionRequests",
                columns: new[] { "DeviceId", "RequestId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeviceActionRequests");

            migrationBuilder.DropIndex(
                name: "IX_DeviceTelemetries_DeviceId_RequestId",
                table: "DeviceTelemetries");

            migrationBuilder.DropColumn(
                name: "OccurredAt",
                table: "DeviceTelemetries");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "DeviceTelemetries");
        }
    }
}
