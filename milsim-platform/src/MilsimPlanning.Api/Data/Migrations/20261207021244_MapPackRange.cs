using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MapPackRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MapMaxZoom",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 16);

            migrationBuilder.AddColumn<int>(
                name: "MapMinZoom",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 13);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TileTestAt",
                table: "FactionPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TileTestError",
                table: "FactionPlans",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TileTestPassed",
                table: "FactionPlans",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MapMaxZoom",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "MapMinZoom",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "TileTestAt",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "TileTestError",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "TileTestPassed",
                table: "FactionPlans");
        }
    }
}
