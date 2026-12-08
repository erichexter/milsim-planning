using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FieldPage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FieldId",
                table: "FactionPlans",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Fields",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AoBoundaryGeoJson = table.Column<string>(type: "text", nullable: true),
                    BasemapJson = table.Column<string>(type: "text", nullable: true),
                    FpsLimits = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    EyeProtection = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    WaiverUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Fields", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FieldStaff",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FieldStaff", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FieldStaff_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FieldStaff_Fields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "Fields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FactionPlans_FieldId",
                table: "FactionPlans",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldStaff_AccountId",
                table: "FieldStaff",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldStaff_FieldId_AccountId",
                table: "FieldStaff",
                columns: new[] { "FieldId", "AccountId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FieldStaff_OneOwner",
                table: "FieldStaff",
                column: "FieldId",
                unique: true,
                filter: "\"Role\" = 2");

            migrationBuilder.AddForeignKey(
                name: "FK_FactionPlans_Fields_FieldId",
                table: "FactionPlans",
                column: "FieldId",
                principalTable: "Fields",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FactionPlans_Fields_FieldId",
                table: "FactionPlans");

            migrationBuilder.DropTable(
                name: "FieldStaff");

            migrationBuilder.DropTable(
                name: "Fields");

            migrationBuilder.DropIndex(
                name: "IX_FactionPlans_FieldId",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "FieldId",
                table: "FactionPlans");
        }
    }
}
