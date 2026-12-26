using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyOverview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TagesuebersichtErledigtBis",
                table: "Benutzer",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "TagesuebersichtUm",
                table: "Benutzer",
                type: "time(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TagesuebersichtErledigtBis",
                table: "Benutzer");

            migrationBuilder.DropColumn(
                name: "TagesuebersichtUm",
                table: "Benutzer");
        }
    }
}
