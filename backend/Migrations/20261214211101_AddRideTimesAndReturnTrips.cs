using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddRideTimesAndReturnTrips : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing route segments are the way there.
            migrationBuilder.AddColumn<string>(
                name: "Art",
                table: "Teilstrecken",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Hinfahrt")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "Terminzeit",
                table: "Teilstrecken",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AbgeschlossenAm",
                table: "Fahrten",
                type: "datetime(6)",
                nullable: true);

            // The new index is created first: the foreign key on FahrtId must always keep an index.
            migrationBuilder.CreateIndex(
                name: "IX_Teilstrecken_FahrtId_FahrgastId_Art",
                table: "Teilstrecken",
                columns: new[] { "FahrtId", "FahrgastId", "Art" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_Teilstrecken_FahrtId_FahrgastId",
                table: "Teilstrecken");

            // Until now the last check mark wrote its moment in UTC as the end of the ride. Planned ends are
            // whole minutes, the moment of the check mark has seconds: it moves to its own column.
            migrationBuilder.Sql(
                "UPDATE Fahrten SET AbgeschlossenAm = Endzeit, Endzeit = NULL " +
                "WHERE Status = 'Abgeschlossen' AND Endzeit IS NOT NULL " +
                "AND (SECOND(Endzeit) <> 0 OR MICROSECOND(Endzeit) <> 0);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE Fahrten SET Endzeit = AbgeschlossenAm WHERE Endzeit IS NULL AND AbgeschlossenAm IS NOT NULL;");

            // The earlier model knows no return trips and allows only one segment per guest and ride.
            migrationBuilder.Sql("DELETE FROM Teilstrecken WHERE Art = 'Rueckfahrt';");

            migrationBuilder.CreateIndex(
                name: "IX_Teilstrecken_FahrtId_FahrgastId",
                table: "Teilstrecken",
                columns: new[] { "FahrtId", "FahrgastId" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_Teilstrecken_FahrtId_FahrgastId_Art",
                table: "Teilstrecken");

            migrationBuilder.DropColumn(
                name: "Art",
                table: "Teilstrecken");

            migrationBuilder.DropColumn(
                name: "Terminzeit",
                table: "Teilstrecken");

            migrationBuilder.DropColumn(
                name: "AbgeschlossenAm",
                table: "Fahrten");
        }
    }
}
