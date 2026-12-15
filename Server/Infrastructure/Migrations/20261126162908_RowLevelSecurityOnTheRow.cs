using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RowLevelSecurityOnTheRow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // node, node_property and edge get columns no existing row has a value for. They are
            // emptied, and without an identity the service clears every projection on its next start
            // and reads all topics again (ProjectionIdentityProvider).
            migrationBuilder.Sql("DELETE FROM projection_identity;");
            migrationBuilder.Sql("TRUNCATE node, node_property, edge;");

            migrationBuilder.DropForeignKey(
                name: "FK_node_property_node_node_id",
                table: "node_property");

            migrationBuilder.DropIndex(
                name: "visible_property_lookup_idx",
                table: "visible_property");

            migrationBuilder.AddColumn<string>(
                name: "classification_identifier",
                table: "node_property",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "object_classification",
                table: "edge",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "subject_classification",
                table: "edge",
                type: "text",
                nullable: false);

            migrationBuilder.CreateTable(
                name: "visible_classification",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visible_classification", x => new { x.user_group_id, x.use_case_id, x.classification_identifier });
                });

            migrationBuilder.CreateIndex(
                name: "visible_property_lookup_idx",
                table: "visible_property",
                columns: new[] { "use_case_id", "classification_identifier", "property_identifier", "user_group_id" })
                .Annotation("Relational:Collation", new[] { null, "C", "C", null });

            migrationBuilder.CreateIndex(
                name: "node_id_class_key",
                table: "node",
                columns: new[] { "id", "classification_identifier" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "visible_classification_lookup_idx",
                table: "visible_classification",
                columns: new[] { "use_case_id", "classification_identifier", "user_group_id" })
                .Annotation("Relational:Collation", new[] { null, "C", null });

            // The classification on node_property and edge is a copy of the node's. These keys make
            // it impossible for the copy to differ, so a policy that reads it decides exactly as one
            // that joins node would. Raw SQL: modelled, each key would bring an index nothing reads.
            // A node cannot change its classification while rows refer to it.
            migrationBuilder.Sql("""
                ALTER TABLE node_property ADD CONSTRAINT node_property_node_fk
                  FOREIGN KEY (node_id, classification_identifier)
                  REFERENCES node (id, classification_identifier) ON DELETE CASCADE;

                ALTER TABLE edge ADD CONSTRAINT edge_subject_fk
                  FOREIGN KEY (subject_id, subject_classification)
                  REFERENCES node (id, classification_identifier) ON DELETE CASCADE;

                ALTER TABLE edge ADD CONSTRAINT edge_object_fk
                  FOREIGN KEY (object_id, object_classification)
                  REFERENCES node (id, classification_identifier) ON DELETE CASCADE;
                """);

            // visible_classification is visible_property reduced to (group, use case, classification),
            // kept by the database itself: whoever writes visible_property, by whatever statement,
            // the reduction follows in the same transaction.
            migrationBuilder.Sql("""
                CREATE FUNCTION mcp_sync_visible_classification() RETURNS trigger
                LANGUAGE plpgsql AS $fn$
                BEGIN
                  IF TG_OP = 'TRUNCATE' THEN
                    TRUNCATE visible_classification;
                    RETURN NULL;
                  END IF;

                  IF TG_OP IN ('DELETE', 'UPDATE') THEN
                    DELETE FROM visible_classification vc
                     USING (SELECT DISTINCT user_group_id, use_case_id, classification_identifier
                              FROM old_rows) o
                     WHERE vc.user_group_id = o.user_group_id
                       AND vc.use_case_id = o.use_case_id
                       AND vc.classification_identifier = o.classification_identifier
                       AND NOT EXISTS (
                           SELECT 1 FROM visible_property vp
                            WHERE vp.user_group_id = o.user_group_id
                              AND vp.use_case_id = o.use_case_id
                              AND vp.classification_identifier = o.classification_identifier);
                  END IF;

                  IF TG_OP IN ('INSERT', 'UPDATE') THEN
                    INSERT INTO visible_classification (user_group_id, use_case_id, classification_identifier)
                    SELECT DISTINCT user_group_id, use_case_id, classification_identifier FROM new_rows
                    ON CONFLICT DO NOTHING;
                  END IF;

                  RETURN NULL;
                END
                $fn$;

                CREATE TRIGGER visible_property_inserted AFTER INSERT ON visible_property
                  REFERENCING NEW TABLE AS new_rows
                  FOR EACH STATEMENT EXECUTE FUNCTION mcp_sync_visible_classification();

                CREATE TRIGGER visible_property_updated AFTER UPDATE ON visible_property
                  REFERENCING OLD TABLE AS old_rows NEW TABLE AS new_rows
                  FOR EACH STATEMENT EXECUTE FUNCTION mcp_sync_visible_classification();

                CREATE TRIGGER visible_property_deleted AFTER DELETE ON visible_property
                  REFERENCING OLD TABLE AS old_rows
                  FOR EACH STATEMENT EXECUTE FUNCTION mcp_sync_visible_classification();

                CREATE TRIGGER visible_property_truncated AFTER TRUNCATE ON visible_property
                  FOR EACH STATEMENT EXECUTE FUNCTION mcp_sync_visible_classification();

                INSERT INTO visible_classification (user_group_id, use_case_id, classification_identifier)
                SELECT DISTINCT user_group_id, use_case_id, classification_identifier FROM visible_property;
                """);

            // A policy is evaluated with the privileges of the querying role.
            migrationBuilder.Sql("GRANT SELECT ON visible_classification TO mcp_reader;");

            // The rules of InitialCreate, decided on the row itself: no policy reads a
            // table that has a policy of its own, so each check is one index-only probe - or, over
            // many rows, one hash of the caller's rights per query; the planner picks.
            //
            // (SELECT current_use_case()) and (SELECT current_groups()) are evaluated once per query
            // instead of once per row; the cast keeps ANY from reading the subquery as a set.
            // COLLATE "C" matches the lookup indexes. Equality is the same as under the database
            // collation, which is deterministic; only the comparison is cheaper.
            migrationBuilder.Sql("""
                DROP POLICY node_visible          ON node;
                DROP POLICY node_property_visible ON node_property;
                DROP POLICY edge_visible          ON edge;

                CREATE POLICY node_visible ON node FOR SELECT TO mcp_reader
                USING (EXISTS (
                  SELECT 1 FROM visible_classification vc
                   WHERE vc.use_case_id               = (SELECT current_use_case())
                     AND vc.classification_identifier = node.classification_identifier COLLATE "C"
                     AND vc.user_group_id             = ANY ((SELECT current_groups())::uuid[])
                ));

                CREATE POLICY node_property_visible ON node_property FOR SELECT TO mcp_reader
                USING (EXISTS (
                  SELECT 1 FROM visible_property vp
                   WHERE vp.use_case_id               = (SELECT current_use_case())
                     AND vp.classification_identifier = node_property.classification_identifier COLLATE "C"
                     AND vp.property_identifier       = node_property.property_identifier COLLATE "C"
                     AND vp.user_group_id             = ANY ((SELECT current_groups())::uuid[])
                ));

                CREATE POLICY edge_visible ON edge FOR SELECT TO mcp_reader
                USING (
                  EXISTS (
                    SELECT 1 FROM visible_classification vc
                     WHERE vc.use_case_id               = (SELECT current_use_case())
                       AND vc.classification_identifier = edge.subject_classification COLLATE "C"
                       AND vc.user_group_id             = ANY ((SELECT current_groups())::uuid[]))
                  AND
                  EXISTS (
                    SELECT 1 FROM visible_classification vc
                     WHERE vc.use_case_id               = (SELECT current_use_case())
                       AND vc.classification_identifier = edge.object_classification COLLATE "C"
                       AND vc.user_group_id             = ANY ((SELECT current_groups())::uuid[]))
                );
                """);

            // The planner costs a policy as a probe per row even where it hashes. That pushes ordinary
            // queries of the reader over the JIT thresholds, and compiling then takes longer than
            // running (about a second on a view of 4000 nodes).
            migrationBuilder.Sql("ALTER ROLE mcp_reader SET jit = off;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER ROLE mcp_reader RESET jit;");

            // Reads node_property.classification_identifier; the service generates it again on start.
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_property;");

            migrationBuilder.Sql("""
                DROP POLICY node_visible          ON node;
                DROP POLICY node_property_visible ON node_property;
                DROP POLICY edge_visible          ON edge;

                CREATE POLICY node_visible ON node FOR SELECT TO mcp_reader
                USING (EXISTS (
                  SELECT 1 FROM visible_property vp
                   WHERE vp.use_case_id               = current_use_case()
                     AND vp.classification_identifier = node.classification_identifier
                     AND vp.user_group_id             = ANY (current_groups())
                ));

                CREATE POLICY node_property_visible ON node_property FOR SELECT TO mcp_reader
                USING (EXISTS (
                  SELECT 1
                    FROM node n
                    JOIN visible_property vp
                      ON vp.classification_identifier = n.classification_identifier
                     AND vp.property_identifier       = node_property.property_identifier
                   WHERE n.id             = node_property.node_id
                     AND vp.use_case_id   = current_use_case()
                     AND vp.user_group_id = ANY (current_groups())
                ));

                CREATE POLICY edge_visible ON edge FOR SELECT TO mcp_reader
                USING (
                  EXISTS (SELECT 1 FROM node WHERE node.id = edge.subject_id)
                  AND
                  EXISTS (SELECT 1 FROM node WHERE node.id = edge.object_id)
                );

                DROP TRIGGER visible_property_inserted  ON visible_property;
                DROP TRIGGER visible_property_updated   ON visible_property;
                DROP TRIGGER visible_property_deleted   ON visible_property;
                DROP TRIGGER visible_property_truncated ON visible_property;
                DROP FUNCTION mcp_sync_visible_classification();

                ALTER TABLE edge DROP CONSTRAINT edge_object_fk;
                ALTER TABLE edge DROP CONSTRAINT edge_subject_fk;
                ALTER TABLE node_property DROP CONSTRAINT node_property_node_fk;
                """);

            migrationBuilder.DropTable(
                name: "visible_classification");

            migrationBuilder.DropIndex(
                name: "visible_property_lookup_idx",
                table: "visible_property");

            migrationBuilder.DropIndex(
                name: "node_id_class_key",
                table: "node");

            migrationBuilder.DropColumn(
                name: "classification_identifier",
                table: "node_property");

            migrationBuilder.DropColumn(
                name: "object_classification",
                table: "edge");

            migrationBuilder.DropColumn(
                name: "subject_classification",
                table: "edge");

            migrationBuilder.CreateIndex(
                name: "visible_property_lookup_idx",
                table: "visible_property",
                columns: new[] { "use_case_id", "classification_identifier", "property_identifier" });

            migrationBuilder.AddForeignKey(
                name: "FK_node_property_node_node_id",
                table: "node_property",
                column: "node_id",
                principalTable: "node",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
