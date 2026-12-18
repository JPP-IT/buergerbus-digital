using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261217120000_AddInactivePassengerRetentionDays")]
    public partial class AddInactivePassengerRetentionDays : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InactivePassengerRetentionDays",
                table: "SystemSettings",
                type: "int",
                nullable: false,
                defaultValue: 60);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InactivePassengerRetentionDays",
                table: "SystemSettings");
        }
    }
}
