using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveEventPlayerEmergencyContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Events made before this carry the key in their question list; the page would show an input for it.
            migrationBuilder.Sql("UPDATE \"FieldEvents\" SET \"SignUpQuestions\" = array_remove(\"SignUpQuestions\", 'emergencyContact')");
            migrationBuilder.DropColumn(
                name: "EmergencyContact",
                table: "EventPlayers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmergencyContact",
                table: "EventPlayers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
