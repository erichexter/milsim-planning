using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class M0Foundations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    EmailConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EmailConfirmedFor = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Accounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FactionPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: true),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FieldName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    EventSiteUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Description = table.Column<string>(type: "text", nullable: true),
                    SideName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ShortName = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SideColor = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    OpforName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Cap = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FactionPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmailConfirmationCodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    CodeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailConfirmationCodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailConfirmationCodes_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FactionStaff",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AddedByAccountId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FactionStaff", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FactionStaff_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FactionStaff_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InfoSections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    BodyMarkdown = table.Column<string>(type: "text", nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InfoSections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InfoSections_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapResources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalUrl = table.Column<string>(type: "text", nullable: true),
                    Instructions = table.Column<string>(type: "text", nullable: true),
                    R2Key = table.Column<string>(type: "text", nullable: true),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    ContentType = table.Column<string>(type: "text", nullable: true),
                    Order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapResources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapResources_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NotificationBlasts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "text", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecipientCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationBlasts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationBlasts_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanActivities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Detail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Via = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanActivities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanActivities_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Platoons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    IsCommandElement = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Platoons", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Platoons_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InfoSectionAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InfoSectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    R2Key = table.Column<string>(type: "text", nullable: false),
                    FriendlyName = table.Column<string>(type: "text", nullable: false),
                    ContentType = table.Column<string>(type: "text", nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InfoSectionAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InfoSectionAttachments_InfoSections_InfoSectionId",
                        column: x => x.InfoSectionId,
                        principalTable: "InfoSections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Squads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlatoonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Squads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Squads_Platoons_PlatoonId",
                        column: x => x.PlatoonId,
                        principalTable: "Platoons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EventPlayers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Callsign = table.Column<string>(type: "text", nullable: true),
                    TeamAffiliation = table.Column<string>(type: "text", nullable: true),
                    Role = table.Column<string>(type: "text", nullable: true),
                    UnitRole = table.Column<int>(type: "integer", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    PlatoonId = table.Column<Guid>(type: "uuid", nullable: true),
                    SquadId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventPlayers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EventPlayers_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EventPlayers_Platoons_PlatoonId",
                        column: x => x.PlatoonId,
                        principalTable: "Platoons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EventPlayers_Squads_SquadId",
                        column: x => x.SquadId,
                        principalTable: "Squads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "RosterChangeRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventPlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Note = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CommanderNote = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RosterChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RosterChangeRequests_EventPlayers_EventPlayerId",
                        column: x => x.EventPlayerId,
                        principalTable: "EventPlayers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RosterChangeRequests_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_Email",
                table: "Accounts",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_EmailConfirmationCodes_AccountId_CreatedAt",
                table: "EmailConfirmationCodes",
                columns: new[] { "AccountId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EventPlayers_AccountId",
                table: "EventPlayers",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_EventPlayers_FactionPlanId_Email",
                table: "EventPlayers",
                columns: new[] { "FactionPlanId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventPlayers_PlatoonId",
                table: "EventPlayers",
                column: "PlatoonId");

            migrationBuilder.CreateIndex(
                name: "IX_EventPlayers_SquadId",
                table: "EventPlayers",
                column: "SquadId");

            migrationBuilder.CreateIndex(
                name: "IX_FactionStaff_AccountId",
                table: "FactionStaff",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_FactionStaff_FactionPlanId_AccountId",
                table: "FactionStaff",
                columns: new[] { "FactionPlanId", "AccountId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FactionStaff_OneOwner",
                table: "FactionStaff",
                column: "FactionPlanId",
                unique: true,
                filter: "\"Role\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_InfoSectionAttachments_InfoSectionId",
                table: "InfoSectionAttachments",
                column: "InfoSectionId");

            migrationBuilder.CreateIndex(
                name: "IX_InfoSections_FactionPlanId_Order",
                table: "InfoSections",
                columns: new[] { "FactionPlanId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_MapResources_FactionPlanId_Order",
                table: "MapResources",
                columns: new[] { "FactionPlanId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBlasts_FactionPlanId",
                table: "NotificationBlasts",
                column: "FactionPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanActivities_FactionPlanId_At",
                table: "PlanActivities",
                columns: new[] { "FactionPlanId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Platoons_FactionPlanId_Order",
                table: "Platoons",
                columns: new[] { "FactionPlanId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_RosterChangeRequests_EventPlayerId_Status",
                table: "RosterChangeRequests",
                columns: new[] { "EventPlayerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RosterChangeRequests_FactionPlanId_Status",
                table: "RosterChangeRequests",
                columns: new[] { "FactionPlanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Squads_PlatoonId_Order",
                table: "Squads",
                columns: new[] { "PlatoonId", "Order" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmailConfirmationCodes");

            migrationBuilder.DropTable(
                name: "FactionStaff");

            migrationBuilder.DropTable(
                name: "InfoSectionAttachments");

            migrationBuilder.DropTable(
                name: "MapResources");

            migrationBuilder.DropTable(
                name: "NotificationBlasts");

            migrationBuilder.DropTable(
                name: "PlanActivities");

            migrationBuilder.DropTable(
                name: "RosterChangeRequests");

            migrationBuilder.DropTable(
                name: "Accounts");

            migrationBuilder.DropTable(
                name: "InfoSections");

            migrationBuilder.DropTable(
                name: "EventPlayers");

            migrationBuilder.DropTable(
                name: "Squads");

            migrationBuilder.DropTable(
                name: "Platoons");

            migrationBuilder.DropTable(
                name: "FactionPlans");
        }
    }
}
