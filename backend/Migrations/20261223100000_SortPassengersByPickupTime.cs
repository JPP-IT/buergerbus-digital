using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class SortPassengersByPickupTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The passengers were numbered as they were entered, but always shown by pickup time. Now the number decides
            // if there is one, so only those that somebody sets from now on may be there.
            migrationBuilder.Sql("UPDATE Teilstrecken SET Reihenfolge = NULL WHERE Reihenfolge IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
