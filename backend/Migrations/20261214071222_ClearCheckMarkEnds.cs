using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class ClearCheckMarkEnds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The last check mark used to enter its own moment as the end, in UTC. Planned times have no seconds.
            migrationBuilder.Sql("UPDATE Fahrten SET Endzeit = NULL WHERE SECOND(Endzeit) <> 0 OR MICROSECOND(Endzeit) <> 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
