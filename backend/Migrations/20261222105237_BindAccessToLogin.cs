using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuergerbusAPI.Migrations
{
    /// <inheritdoc />
    public partial class BindAccessToLogin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IpAddressHash",
                table: "RefreshSessions");

            migrationBuilder.DropColumn(
                name: "UserAgentHash",
                table: "RefreshSessions");

            migrationBuilder.AddColumn<Guid>(
                name: "FamilyId",
                table: "RefreshSessions",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci");

            // Open logins go on, each on its own.
            migrationBuilder.Sql("UPDATE RefreshSessions SET FamilyId = Id;");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshSessions_FamilyId",
                table: "RefreshSessions",
                column: "FamilyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefreshSessions_FamilyId",
                table: "RefreshSessions");

            migrationBuilder.DropColumn(
                name: "FamilyId",
                table: "RefreshSessions");

            migrationBuilder.AddColumn<string>(
                name: "IpAddressHash",
                table: "RefreshSessions",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "UserAgentHash",
                table: "RefreshSessions",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }
    }
}
