using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GraphProjectionNetRebuild : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "graph_node_rebuild");

            migrationBuilder.DropTable(
                name: "graph_relation_rebuild");

            migrationBuilder.DropColumn(
                name: "rebuild_started_at",
                table: "graph_checkpoint");

            migrationBuilder.DropColumn(
                name: "topic_id",
                table: "graph_checkpoint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "rebuild_started_at",
                table: "graph_checkpoint",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "topic_id",
                table: "graph_checkpoint",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "graph_node_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_node_rebuild", x => new { x.use_case_id, x.node_id });
                });

            migrationBuilder.CreateTable(
                name: "graph_relation_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    predicate = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    @object = table.Column<string>(name: "object", type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_relation_rebuild", x => new { x.use_case_id, x.subject, x.predicate, x.@object });
                });

            // The default privileges grant mcp_reader every new table; these hold nodes of every use case.
            migrationBuilder.Sql("REVOKE ALL ON graph_node_rebuild, graph_relation_rebuild FROM mcp_reader;");
        }
    }
}
