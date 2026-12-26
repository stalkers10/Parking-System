using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReservationChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAtUtc",
                table: "Reservations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReservationExtensions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReservationId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OldEndUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NewEndUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PriceXaf = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    HoldUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaymentStartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReservationExtensions", x => x.Id);
                    table.CheckConstraint("CK_ReservationExtensions_NewEndAfterOldEnd", "[NewEndUtc] > [OldEndUtc]");
                    table.ForeignKey(
                        name: "FK_ReservationExtensions_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReservationExtensions_Code",
                table: "ReservationExtensions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReservationExtensions_ReservationId",
                table: "ReservationExtensions",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_ReservationExtensions_Status",
                table: "ReservationExtensions",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReservationExtensions");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "Reservations");
        }
    }
}
