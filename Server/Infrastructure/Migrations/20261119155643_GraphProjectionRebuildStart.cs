using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GraphProjectionRebuildStart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "rebuild_started_at",
                table: "graph_checkpoint",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "rebuild_started_at",
                table: "graph_checkpoint");
        }
    }
}
