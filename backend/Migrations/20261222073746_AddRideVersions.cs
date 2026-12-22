using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddRideVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "FahrtSerien",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GeaendertAm",
                table: "Fahrten",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GeaendertVonUserId",
                table: "Fahrten",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HakenStand",
                table: "Fahrten",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SerieStand",
                table: "Fahrten",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Fahrten",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Fahrten_GeaendertVonUserId",
                table: "Fahrten",
                column: "GeaendertVonUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_EntityType_EntityId",
                table: "AuditLogs",
                columns: new[] { "EntityType", "EntityId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Fahrten_Benutzer_GeaendertVonUserId",
                table: "Fahrten",
                column: "GeaendertVonUserId",
                principalTable: "Benutzer",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Fahrten_Benutzer_GeaendertVonUserId",
                table: "Fahrten");

            migrationBuilder.DropIndex(
                name: "IX_Fahrten_GeaendertVonUserId",
                table: "Fahrten");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_EntityType_EntityId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "FahrtSerien");

            migrationBuilder.DropColumn(
                name: "GeaendertAm",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "GeaendertVonUserId",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "HakenStand",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "SerieStand",
                table: "Fahrten");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Fahrten");
        }
    }
}
