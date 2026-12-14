using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class MoveVehicleRecordsToVehicleInitiative : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Vehicles that were moved to another initiative earlier left these rows behind.
            migrationBuilder.Sql("UPDATE Wartungen w JOIN Fahrzeuge f ON f.Id = w.FahrzeugId SET w.InitiativeId = f.InitiativeId WHERE w.InitiativeId <> f.InitiativeId;");
            migrationBuilder.Sql("UPDATE Schaeden s JOIN Fahrzeuge f ON f.Id = s.FahrzeugId SET s.InitiativeId = f.InitiativeId WHERE s.InitiativeId <> f.InitiativeId;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
