using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BriefingEditor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Audience",
                table: "InfoSections",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "InTracking",
                table: "InfoSections",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockedAt",
                table: "InfoSections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LockedByAccountId",
                table: "InfoSections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedByName",
                table: "InfoSections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedVia",
                table: "InfoSections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "InfoSections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PublishedAudience",
                table: "InfoSections",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "PublishedBodyMarkdown",
                table: "InfoSections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishedBy",
                table: "InfoSections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishedTitle",
                table: "InfoSections",
                type: "text",
                nullable: true);

            // Every section that exists today is already read by its side. Without this they would all
            // become drafts, and a live plan's whole briefing would vanish from its players on deploy.
            // Audience and PublishedAudience both default to 0 (everyone), which is what they could see.
            migrationBuilder.Sql(
                "UPDATE \"InfoSections\" SET \"PublishedTitle\" = \"Title\", \"PublishedBodyMarkdown\" = \"BodyMarkdown\", \"PublishedAt\" = now();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Audience",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "InTracking",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "LockedAt",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "LockedByAccountId",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "LockedByName",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "LockedVia",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "PublishedAudience",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "PublishedBodyMarkdown",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "PublishedBy",
                table: "InfoSections");

            migrationBuilder.DropColumn(
                name: "PublishedTitle",
                table: "InfoSections");
        }
    }
}
