using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Recruiting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ApproveOffListJoins",
                table: "FactionPlans",
                type: "boolean",
                nullable: false,
                // ON for every plan that already exists (Q20). The generated default was false, which is the
                 // UNSAFE direction: a public link would start adding strangers to sides directly.
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JoinLinkClosedAt",
                table: "FactionPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JoinLinkClosesAt",
                table: "FactionPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "JoinLinkOpenCount",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "JoinSlug",
                table: "FactionPlans",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WaitlistWhenFull",
                table: "FactionPlans",
                type: "boolean",
                nullable: false,
                // ON for every plan that already exists. A full side with no waitlist turns people away
                 // silently, and the leader never learns there was demand.
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ApprovedAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ApprovedByAccountId",
                table: "EventPlayers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JoinedByLinkAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OfferExpiresAt",
                table: "EventPlayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "EventPlayers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_FactionPlans_JoinSlug",
                table: "FactionPlans",
                column: "JoinSlug",
                unique: true,
                filter: "\"JoinSlug\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FactionPlans_JoinSlug",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "ApproveOffListJoins",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "JoinLinkClosedAt",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "JoinLinkClosesAt",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "JoinLinkOpenCount",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "JoinSlug",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "WaitlistWhenFull",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "ApprovedByAccountId",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "JoinedByLinkAt",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "OfferExpiresAt",
                table: "EventPlayers");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "EventPlayers");
        }
    }
}
