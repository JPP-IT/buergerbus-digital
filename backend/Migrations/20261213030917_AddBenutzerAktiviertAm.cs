using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddBenutzerAktiviertAm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AktiviertAm",
                table: "Benutzer",
                type: "datetime(6)",
                nullable: true);

            // Accounts created before this migration already have a password and count as active.
            migrationBuilder.Sql("UPDATE Benutzer SET AktiviertAm = AngelegtAm;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AktiviertAm",
                table: "Benutzer");
        }
    }
}
