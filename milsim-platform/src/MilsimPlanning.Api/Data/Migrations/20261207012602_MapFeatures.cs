using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MapFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AoBoundaryGeoJson",
                table: "FactionPlans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BasemapJson",
                table: "FactionPlans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CenterLatE7",
                table: "FactionPlans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CenterLonE7",
                table: "FactionPlans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GridCellMeters",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GridLabelPlacement",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GridLabelSize",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "GridLineColor",
                table: "FactionPlans",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "white");

            migrationBuilder.AddColumn<int>(
                name: "GridLineOpacityPct",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GridLineWidthPx",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GridMode",
                table: "FactionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GridOriginLatE7",
                table: "FactionPlans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GridOriginLonE7",
                table: "FactionPlans",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MapPois",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    WireId = table.Column<long>(type: "bigint", nullable: false),
                    Icon = table.Column<int>(type: "integer", nullable: false),
                    Color = table.Column<int>(type: "integer", nullable: false),
                    Affiliation = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    LatE7 = table.Column<int>(type: "integer", nullable: false),
                    LonE7 = table.Column<int>(type: "integer", nullable: false),
                    RadiusM = table.Column<int>(type: "integer", nullable: false),
                    AudienceScope = table.Column<int>(type: "integer", nullable: false),
                    AudienceUnitWireId = table.Column<long>(type: "bigint", nullable: true),
                    IsObjective = table.Column<bool>(type: "boolean", nullable: false),
                    ExpireT = table.Column<long>(type: "bigint", nullable: false),
                    Retracted = table.Column<bool>(type: "boolean", nullable: false),
                    AuthorWireId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AudienceUnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeadersOnly = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapPois", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapPois_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapRoutes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    WireId = table.Column<long>(type: "bigint", nullable: false),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Color = table.Column<int>(type: "integer", nullable: false),
                    AuthorWireId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapRoutes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapRoutes_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapStreetLabels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    GeometryJson = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapStreetLabels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapStreetLabels_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapStructures",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    LatE7 = table.Column<int>(type: "integer", nullable: false),
                    LonE7 = table.Column<int>(type: "integer", nullable: false),
                    FootprintJson = table.Column<string>(type: "text", nullable: true),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapStructures", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapStructures_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapZones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    PolygonJson = table.Column<string>(type: "text", nullable: false),
                    FillColorRgb = table.Column<int>(type: "integer", nullable: false),
                    FillOpacityPct = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AudienceScope = table.Column<int>(type: "integer", nullable: false),
                    AudienceUnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeadersOnly = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapZones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapZones_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapRoutePoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RouteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    LatE7 = table.Column<int>(type: "integer", nullable: false),
                    LonE7 = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapRoutePoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapRoutePoints_MapRoutes_RouteId",
                        column: x => x.RouteId,
                        principalTable: "MapRoutes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MapPois_FactionPlanId_WireId",
                table: "MapPois",
                columns: new[] { "FactionPlanId", "WireId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MapRoutePoints_RouteId",
                table: "MapRoutePoints",
                column: "RouteId");

            migrationBuilder.CreateIndex(
                name: "IX_MapRoutes_FactionPlanId_WireId",
                table: "MapRoutes",
                columns: new[] { "FactionPlanId", "WireId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MapStreetLabels_FactionPlanId",
                table: "MapStreetLabels",
                column: "FactionPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_MapStructures_FactionPlanId",
                table: "MapStructures",
                column: "FactionPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_MapZones_FactionPlanId",
                table: "MapZones",
                column: "FactionPlanId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MapPois");

            migrationBuilder.DropTable(
                name: "MapRoutePoints");

            migrationBuilder.DropTable(
                name: "MapStreetLabels");

            migrationBuilder.DropTable(
                name: "MapStructures");

            migrationBuilder.DropTable(
                name: "MapZones");

            migrationBuilder.DropTable(
                name: "MapRoutes");

            migrationBuilder.DropColumn(
                name: "AoBoundaryGeoJson",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "BasemapJson",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "CenterLatE7",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "CenterLonE7",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridCellMeters",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridLabelPlacement",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridLabelSize",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridLineColor",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridLineOpacityPct",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridLineWidthPx",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridMode",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridOriginLatE7",
                table: "FactionPlans");

            migrationBuilder.DropColumn(
                name: "GridOriginLonE7",
                table: "FactionPlans");
        }
    }
}
