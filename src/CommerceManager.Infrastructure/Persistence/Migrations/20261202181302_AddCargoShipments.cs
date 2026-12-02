using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCargoShipments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CargoShipments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Carrier = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OrderCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IntegrationCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    WaybillNumber = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ReceiverName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ReceiverPhone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReceiverAddress = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ReceiverCity = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ReceiverTown = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ResultCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ResultMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    TrackingNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    LastStatus = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CancelledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CargoShipments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CargoShipmentPieces",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CargoShipmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Index = table.Column<int>(type: "int", nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Weight = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                    Desi = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CargoShipmentPieces", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CargoShipmentPieces_CargoShipments_CargoShipmentId",
                        column: x => x.CargoShipmentId,
                        principalTable: "CargoShipments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CargoShipmentPieces_Barcode",
                table: "CargoShipmentPieces",
                column: "Barcode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CargoShipmentPieces_CargoShipmentId",
                table: "CargoShipmentPieces",
                column: "CargoShipmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CargoShipments_IntegrationCode",
                table: "CargoShipments",
                column: "IntegrationCode");

            migrationBuilder.CreateIndex(
                name: "IX_CargoShipments_OrderCode",
                table: "CargoShipments",
                column: "OrderCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CargoShipmentPieces");

            migrationBuilder.DropTable(
                name: "CargoShipments");
        }
    }
}
