using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddRideSeriesAndTours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SerieEinzelnGeaendert",
                table: "Fahrten",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SerieId",
                table: "Fahrten",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Tour",
                table: "Fahrten",
                type: "varchar(60)",
                maxLength: 60,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "FahrtSerien",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Regel = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Intervall = table.Column<int>(type: "int", nullable: false),
                    Wochentage = table.Column<int>(type: "int", nullable: false),
                    Beginn = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Ende = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Anzahl = table.Column<int>(type: "int", nullable: true),
                    AngelegtAm = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    AngelegtVonUserId = table.Column<int>(type: "int", nullable: false),
                    InitiativeId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FahrtSerien", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FahrtSerien_Initiativen_InitiativeId",
                        column: x => x.InitiativeId,
                        principalTable: "Initiativen",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Fahrten_SerieId",
                table: "Fahrten",
                column: "SerieId");

            migrationBuilder.CreateIndex(
                name: "IX_FahrtSerien_InitiativeId",
                table: "FahrtSerien",
                column: "InitiativeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Fahrten_FahrtSerien_SerieId",
                table: "Fahrten",
                column: "SerieId",
                principalTable: "FahrtSerien",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Fahrten_FahrtSerien_SerieId",
                table: "Fahrten");

            migrationBuilder.DropTable(
                name: "FahrtSerien");

            migrationBuilder.DropIndex(
                name: "IX_Fahrten_SerieId",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "SerieEinzelnGeaendert",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "SerieId",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "Tour",
                table: "Fahrten");
        }
    }
}
