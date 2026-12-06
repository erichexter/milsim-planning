using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PlacesToClaim : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "EventPlayers",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClaimRevokedAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClaimTokenExpiresAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClaimTokenHash",
                table: "EventPlayers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClaimedAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventPlayers_ClaimTokenHash",
                table: "EventPlayers",
                column: "ClaimTokenHash",
                unique: true,
                filter: "\"ClaimTokenHash\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        /* ROLLING THIS BACK NEEDS A DECISION, and this method does not make it.
         *
         * Down sets Email back to NOT NULL with an empty default. A place to claim has a NULL
         * email, so it becomes "". Two of them on one plan then collide on the unique
         * (FactionPlanId, Email) index and the rollback fails part way.
         *
         * That is the safer of the two outcomes. The alternative is a roster quietly full of
         * players with no address. Deleting unclaimed places instead would throw away work a
         * leader did, so that is not this file's call either.
         *
         * The deploy path does not roll the database back: deploy/wolf-prime/publish.sh says so,
         * and --rollback moves the image only. If this ever has to be undone on real data, decide
         * what happens to unclaimed places first, then write that migration by hand.
         */

            migrationBuilder.DropIndex(
                name: "IX_EventPlayers_ClaimTokenHash",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "ClaimRevokedAt",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "ClaimTokenExpiresAt",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "ClaimTokenHash",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "ClaimedAt",
                table: "EventPlayers");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "EventPlayers",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }
    }
}
