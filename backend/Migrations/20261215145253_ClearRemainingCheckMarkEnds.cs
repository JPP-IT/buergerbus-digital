using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class ClearRemainingCheckMarkEnds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The last check mark used to enter its moment as the end, in UTC and with seconds. AddRideTimesAndReturnTrips
            // moved it to AbgeschlossenAm where the ride was still completed. A ride that got a driver afterwards kept the
            // status "Zugewiesen" and that end. Planned ends are whole minutes.
            migrationBuilder.Sql("UPDATE Fahrten SET Endzeit = NULL WHERE SECOND(Endzeit) <> 0 OR MICROSECOND(Endzeit) <> 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
