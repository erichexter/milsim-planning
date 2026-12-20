using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FieldEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FieldEventId",
                table: "FactionPlans",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FieldEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    StartsAtTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    EndsAtTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SignUpQuestions = table.Column<List<string>>(type: "text[]", nullable: false),
                    CopiedFromId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailPastPlayersOnPublish = table.Column<bool>(type: "boolean", nullable: false),
                    SignUpPublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByAccountId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FieldEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FieldEvents_FieldEvents_CopiedFromId",
                        column: x => x.CopiedFromId,
                        principalTable: "FieldEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FieldEvents_Fields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "Fields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FactionPlans_FieldEventId",
                table: "FactionPlans",
                column: "FieldEventId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldEvents_CopiedFromId",
                table: "FieldEvents",
                column: "CopiedFromId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldEvents_FieldId",
                table: "FieldEvents",
                column: "FieldId");

            migrationBuilder.AddForeignKey(
                name: "FK_FactionPlans_FieldEvents_FieldEventId",
                table: "FactionPlans",
                column: "FieldEventId",
                principalTable: "FieldEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FactionPlans_FieldEvents_FieldEventId",
                table: "FactionPlans");

            migrationBuilder.DropTable(
                name: "FieldEvents");

            migrationBuilder.DropIndex(
                name: "IX_FactionPlans_FieldEventId",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "FieldEventId",
                table: "FactionPlans");
        }
    }
}
