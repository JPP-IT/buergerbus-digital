using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddDriverDutyTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Dienstzeiten",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    FahrerId = table.Column<int>(type: "int", nullable: false),
                    Wochentag = table.Column<int>(type: "int", nullable: false),
                    Von = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    Bis = table.Column<TimeOnly>(type: "time(6)", nullable: false),
                    InitiativeId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Dienstzeiten", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Dienstzeiten_Fahrer_FahrerId",
                        column: x => x.FahrerId,
                        principalTable: "Fahrer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Dienstzeiten_Initiativen_InitiativeId",
                        column: x => x.InitiativeId,
                        principalTable: "Initiativen",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Dienstzeiten_FahrerId",
                table: "Dienstzeiten",
                column: "FahrerId");

            migrationBuilder.CreateIndex(
                name: "IX_Dienstzeiten_InitiativeId",
                table: "Dienstzeiten",
                column: "InitiativeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Dienstzeiten");
        }
    }
}
