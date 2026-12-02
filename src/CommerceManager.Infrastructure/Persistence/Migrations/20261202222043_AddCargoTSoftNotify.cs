using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCargoTSoftNotify : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TSoftNotifiedAt",
                table: "CargoShipments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TSoftNotifyAttempts",
                table: "CargoShipments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TSoftNotifyMessage",
                table: "CargoShipments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TSoftNotifiedAt",
                table: "CargoShipments");

            migrationBuilder.DropColumn(
                name: "TSoftNotifyAttempts",
                table: "CargoShipments");

            migrationBuilder.DropColumn(
                name: "TSoftNotifyMessage",
                table: "CargoShipments");
        }
    }
}
