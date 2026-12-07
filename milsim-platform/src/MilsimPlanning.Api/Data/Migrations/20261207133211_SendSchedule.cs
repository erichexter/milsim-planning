using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SendSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAt",
                table: "SendJobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FollowsDate",
                table: "SendJobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HoldAt",
                table: "SendJobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HoldReason",
                table: "SendJobs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HoldRow",
                table: "SendJobs",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RemindPlayers",
                table: "SendJobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReminderSentAt",
                table: "SendJobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScheduledFor",
                table: "SendJobs",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DueAt",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "FollowsDate",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "HoldAt",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "HoldReason",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "HoldRow",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "RemindPlayers",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "ReminderSentAt",
                table: "SendJobs");

            migrationBuilder.DropColumn(
                name: "ScheduledFor",
                table: "SendJobs");
        }
    }
}
