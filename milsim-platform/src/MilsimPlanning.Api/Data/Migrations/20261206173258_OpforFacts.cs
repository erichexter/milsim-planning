using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OpforFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OpforColor",
                table: "FactionPlans",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpforLeaderEmail",
                table: "FactionPlans",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OpforSize",
                table: "FactionPlans",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OpforColor",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "OpforLeaderEmail",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "OpforSize",
                table: "FactionPlans");
        }
    }
}
