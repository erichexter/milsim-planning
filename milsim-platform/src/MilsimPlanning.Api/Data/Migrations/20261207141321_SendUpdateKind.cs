using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SendUpdateKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "SendJobs",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "send");

            migrationBuilder.AddColumn<string>(
                name: "UpdateJson",
                table: "SendJobs",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Kind",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "UpdateJson",
                table: "SendJobs");
        }
    }
}
