using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddPassengerPhonesAndHints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InactivePassengerRetentionDays",
                table: "SystemSettings",
                type: "int",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<string>(
                name: "Festnetznummer",
                table: "Fahrgaeste",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InactivePassengerRetentionDays",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "Festnetznummer",
                table: "Fahrgaeste");

            migrationBuilder.DropColumn(
                name: "Handynummer",
                table: "Fahrgaeste");

            migrationBuilder.DropColumn(
                name: "Hinweise",
                table: "Fahrgaeste");
        }
    }
}
