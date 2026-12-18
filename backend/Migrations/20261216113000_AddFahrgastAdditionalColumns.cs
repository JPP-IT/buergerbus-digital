using BuergerbusAPI.Data;
using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261216113000_AddFahrgastAdditionalColumns")]
    public partial class AddFahrgastAdditionalColumns : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Handynummer",
                table: "Fahrgaeste",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Hinweise",
                table: "Fahrgaeste",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Festnetznummer",
                table: "Fahrgaeste",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Handynummer",
                table: "Fahrgaeste");

            migrationBuilder.DropColumn(
                name: "Hinweise",
                table: "Fahrgaeste");

            migrationBuilder.DropColumn(
                name: "Festnetznummer",
                table: "Fahrgaeste");
        }
    }
}
