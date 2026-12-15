using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GraphProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // node, node_property and edge are derived from the new graph_* tables from now on.
            // Without an identity the service clears every projection on its next start and reads
            // all topics again (ProjectionIdentityProvider).
            migrationBuilder.Sql("DELETE FROM projection_identity;");

            migrationBuilder.DropTable(
                name: "ingest_state");

            migrationBuilder.DropTable(
                name: "pending_relation");

            migrationBuilder.CreateTable(
                name: "graph_batch",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    app = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    source = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    nodes = table.Column<int>(type: "integer", nullable: false),
                    relations = table.Column<int>(type: "integer", nullable: false),
                    conflicts = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_batch", x => new { x.use_case_id, x.batch_id });
                });

            migrationBuilder.CreateTable(
                name: "graph_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "graph_node",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    classification = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    status = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    property_values = table.Column<string>(type: "jsonb", nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    archived_by = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_cause = table.Column<string>(type: "text", nullable: true),
                    caused_by = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_node", x => new { x.use_case_id, x.node_id });
                });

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
                name: "graph_relation",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    predicate = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    @object = table.Column<string>(name: "object", type: "text", nullable: false, collation: "C"),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_relation", x => new { x.use_case_id, x.subject, x.predicate, x.@object });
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

            migrationBuilder.CreateIndex(
                name: "graph_node_node_idx",
                table: "graph_node",
                column: "node_id");

            migrationBuilder.CreateIndex(
                name: "IX_graph_node_use_case_id_classification",
                table: "graph_node",
                columns: new[] { "use_case_id", "classification" });

            migrationBuilder.CreateIndex(
                name: "graph_relation_object_idx",
                table: "graph_relation",
                column: "object");

            migrationBuilder.CreateIndex(
                name: "graph_relation_subject_idx",
                table: "graph_relation",
                columns: new[] { "subject", "predicate", "object" });

            migrationBuilder.CreateIndex(
                name: "IX_graph_relation_use_case_id_object",
                table: "graph_relation",
                columns: new[] { "use_case_id", "object" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "graph_batch");

            migrationBuilder.DropTable(
                name: "graph_checkpoint");

            migrationBuilder.DropTable(
                name: "graph_node");

            migrationBuilder.DropTable(
                name: "graph_node_rebuild");

            migrationBuilder.DropTable(
                name: "graph_relation");

            migrationBuilder.DropTable(
                name: "graph_relation_rebuild");

            migrationBuilder.CreateTable(
                name: "ingest_state",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_offset = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingest_state", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "pending_relation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_relation", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pending_relation_subject_id_property_uri_object_id",
                table: "pending_relation",
                columns: new[] { "subject_id", "property_uri", "object_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "pending_relation_object_idx",
                table: "pending_relation",
                column: "object_id");
        }
    }
}
