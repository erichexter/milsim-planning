using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MilsimPlanning.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TraceStoredBytes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "StoredBytes",
                table: "MapTraceLayers",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "UploadedByAccountId",
                table: "MapTraceLayers",
                type: "uuid",
                nullable: true);
        
            // A layer that exists today holds at least its source file; the next pin or upload sets the full size.
            migrationBuilder.Sql("UPDATE \"MapTraceLayers\" SET \"StoredBytes\" = \"SizeBytes\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StoredBytes",
                table: "MapTraceLayers");

            migrationBuilder.DropColumn(
                name: "UploadedByAccountId",
                table: "MapTraceLayers");
        }
    }
}
