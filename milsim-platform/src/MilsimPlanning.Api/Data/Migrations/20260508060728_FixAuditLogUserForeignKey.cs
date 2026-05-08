using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FixAuditLogUserForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FrequencyAuditLogs_AspNetUsers_UserId",
                table: "FrequencyAuditLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_FrequencyAuditLogs_AspNetUsers_UserId",
                table: "FrequencyAuditLogs",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FrequencyAuditLogs_AspNetUsers_UserId",
                table: "FrequencyAuditLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_FrequencyAuditLogs_AspNetUsers_UserId",
                table: "FrequencyAuditLogs",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
