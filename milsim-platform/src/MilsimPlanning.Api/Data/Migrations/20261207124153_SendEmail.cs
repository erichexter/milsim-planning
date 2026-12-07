using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SendEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JoinCodeExpiresAt",
                table: "SendJobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "JoinCodeId",
                table: "SendJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "JoinCodeUses",
                table: "SendJobs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SendEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    SendJobId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventPlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SendEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SendEmails_EventPlayers_EventPlayerId",
                        column: x => x.EventPlayerId,
                        principalTable: "EventPlayers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SendEmails_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SendEmails_SendJobs_SendJobId",
                        column: x => x.SendJobId,
                        principalTable: "SendJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SendEmails_EventPlayerId",
                table: "SendEmails",
                column: "EventPlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_SendEmails_FactionPlanId_EventPlayerId",
                table: "SendEmails",
                columns: new[] { "FactionPlanId", "EventPlayerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SendEmails_SendJobId",
                table: "SendEmails",
                column: "SendJobId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SendEmails");

            migrationBuilder.DropColumn(
                name: "JoinCodeExpiresAt",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "JoinCodeId",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "JoinCodeUses",
                table: "SendJobs");
        }
    }
}
