using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroFlow.Data.Migrations
{
    /// <inheritdoc />
    public partial class SyncPendingModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CancellationRules",
                schema: "resv",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MinDaysBeforeDeparture = table.Column<int>(type: "int", nullable: false),
                    RefundPercent = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancellationRules", x => x.Id);
                    table.CheckConstraint("CK_CancelRule_Percent", "[RefundPercent] BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "PricingTierRules",
                schema: "resv",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MinDaysBeforeDeparture = table.Column<int>(type: "int", nullable: false),
                    Multiplier = table.Column<decimal>(type: "decimal(6,3)", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricingTierRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SeatAssignments",
                schema: "resv",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookingSegmentId = table.Column<int>(type: "int", nullable: false),
                    PassengerId = table.Column<int>(type: "int", nullable: false),
                    FlightScheduleId = table.Column<int>(type: "int", nullable: false),
                    AircraftSeatId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeatAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeatAssignments_AircraftSeats_AircraftSeatId",
                        column: x => x.AircraftSeatId,
                        principalSchema: "sched",
                        principalTable: "AircraftSeats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SeatAssignments_BookingSegments_BookingSegmentId",
                        column: x => x.BookingSegmentId,
                        principalSchema: "resv",
                        principalTable: "BookingSegments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SeatAssignments_FlightSchedules_FlightScheduleId",
                        column: x => x.FlightScheduleId,
                        principalSchema: "sched",
                        principalTable: "FlightSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SeatAssignments_Passengers_PassengerId",
                        column: x => x.PassengerId,
                        principalSchema: "resv",
                        principalTable: "Passengers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                schema: "resv",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationRules_MinDaysBeforeDeparture",
                schema: "resv",
                table: "CancellationRules",
                column: "MinDaysBeforeDeparture",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PricingTierRules_MinDaysBeforeDeparture",
                schema: "resv",
                table: "PricingTierRules",
                column: "MinDaysBeforeDeparture",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeatAssignments_AircraftSeatId",
                schema: "resv",
                table: "SeatAssignments",
                column: "AircraftSeatId");

            migrationBuilder.CreateIndex(
                name: "IX_SeatAssignments_BookingSegmentId_PassengerId",
                schema: "resv",
                table: "SeatAssignments",
                columns: new[] { "BookingSegmentId", "PassengerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeatAssignments_FlightScheduleId_AircraftSeatId",
                schema: "resv",
                table: "SeatAssignments",
                columns: new[] { "FlightScheduleId", "AircraftSeatId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeatAssignments_PassengerId",
                schema: "resv",
                table: "SeatAssignments",
                column: "PassengerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CancellationRules",
                schema: "resv");

            migrationBuilder.DropTable(
                name: "PricingTierRules",
                schema: "resv");

            migrationBuilder.DropTable(
                name: "SeatAssignments",
                schema: "resv");

            migrationBuilder.DropTable(
                name: "SystemSettings",
                schema: "resv");
        }
    }
}
