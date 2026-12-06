using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class UploadSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UploadSlots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FactionPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuedToAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    DeclaredBytes = table.Column<long>(type: "bigint", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Bytes = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UploadSlots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UploadSlots_FactionPlans_FactionPlanId",
                        column: x => x.FactionPlanId,
                        principalTable: "FactionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UploadSlots_FactionPlanId_UsedAt",
                table: "UploadSlots",
                columns: new[] { "FactionPlanId", "UsedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_UploadSlots_IssuedAt",
                table: "UploadSlots",
                column: "IssuedAt");

            migrationBuilder.CreateIndex(
                name: "IX_UploadSlots_IssuedToAccountId_UsedAt",
                table: "UploadSlots",
                columns: new[] { "IssuedToAccountId", "UsedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UploadSlots");
        }
    }
}
