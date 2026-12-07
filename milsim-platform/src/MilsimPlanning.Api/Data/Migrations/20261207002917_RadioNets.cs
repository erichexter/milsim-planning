using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RadioNets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MarshalChannel",
                table: "FactionPlans",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RadioRegion",
                table: "FactionPlans",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "US");

            migrationBuilder.CreateTable(
                name: "RadioNets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlatoonId = table.Column<Guid>(type: "uuid", nullable: true),
                    SquadId = table.Column<Guid>(type: "uuid", nullable: true),
                    PrimaryChannel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AlternateChannel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RadioNets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RadioNets_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RadioNets_FactionPlanId_Order",
                table: "RadioNets",
                columns: new[] { "FactionPlanId", "Order" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RadioNets");

            migrationBuilder.DropColumn(
                name: "MarshalChannel",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "RadioRegion",
                table: "FactionPlans");
        }
    }
}
