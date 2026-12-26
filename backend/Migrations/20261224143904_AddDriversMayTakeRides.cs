using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddDriversMayTakeRides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Until now all drivers could. Nobody loses it with the update.
            migrationBuilder.AddColumn<bool>(
                name: "FahrerDuerfenUebernehmen",
                table: "Initiativen",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FahrerDuerfenUebernehmen",
                table: "Initiativen");
        }
    }
}
