using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddRentalRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Mietanfragen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    GastId = table.Column<int>(type: "int", nullable: false),
                    FahrzeugId = table.Column<int>(type: "int", nullable: true),
                    Von = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Bis = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Zweck = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Personenzahl = table.Column<int>(type: "int", nullable: false),
                    Mieter = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Ansprechperson = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Telefon = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Bemerkung = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Antwort = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    AngelegtAm = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    BearbeitetAm = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    BearbeitetVonUserId = table.Column<int>(type: "int", nullable: true),
                    FahrtId = table.Column<int>(type: "int", nullable: true),
                    InitiativeId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Mietanfragen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Mietanfragen_Benutzer_BearbeitetVonUserId",
                        column: x => x.BearbeitetVonUserId,
                        principalTable: "Benutzer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Mietanfragen_Benutzer_GastId",
                        column: x => x.GastId,
                        principalTable: "Benutzer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Mietanfragen_Fahrten_FahrtId",
                        column: x => x.FahrtId,
                        principalTable: "Fahrten",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Mietanfragen_Fahrzeuge_FahrzeugId",
                        column: x => x.FahrzeugId,
                        principalTable: "Fahrzeuge",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Mietanfragen_Initiativen_InitiativeId",
                        column: x => x.InitiativeId,
                        principalTable: "Initiativen",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Mietanfragen_BearbeitetVonUserId",
                table: "Mietanfragen",
                column: "BearbeitetVonUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Mietanfragen_FahrtId",
                table: "Mietanfragen",
                column: "FahrtId");

            migrationBuilder.CreateIndex(
                name: "IX_Mietanfragen_FahrzeugId",
                table: "Mietanfragen",
                column: "FahrzeugId");

            migrationBuilder.CreateIndex(
                name: "IX_Mietanfragen_GastId",
                table: "Mietanfragen",
                column: "GastId");

            migrationBuilder.CreateIndex(
                name: "IX_Mietanfragen_InitiativeId_Status",
                table: "Mietanfragen",
                columns: new[] { "InitiativeId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Mietanfragen");
        }
    }
}
