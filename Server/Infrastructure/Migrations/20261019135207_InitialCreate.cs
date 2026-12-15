using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "classification",
                columns: table => new
                {
                    identifier = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    view_name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classification", x => x.identifier);
                });

            migrationBuilder.CreateTable(
                name: "edge",
                columns: table => new
                {
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_edge", x => new { x.subject_id, x.property_uri, x.object_id });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_access_checkpoint",
                columns: table => new
                {
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    topic = table.Column<string>(type: "text", nullable: false),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_checkpoint", x => new { x.consumer_group, x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_access_classification_rights",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_classification_rights", x => new { x.use_case_id, x.user_group_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_access_user_group",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    path = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_user_group", x => x.user_group_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_usecase_checkpoint",
                columns: table => new
                {
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    topic = table.Column<string>(type: "text", nullable: false),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_usecase_checkpoint", x => new { x.consumer_group, x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_usecase_use_case",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_usecase_use_case", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification", x => new { x.guideline_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_entry",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    classification_property_id = table.Column<string>(type: "text", nullable: false),
                    property_identifier = table.Column<string>(type: "text", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    data_type = table.Column<string>(type: "text", nullable: false),
                    enum_values = table.Column<string[]>(type: "text[]", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_entry", x => new { x.guideline_id, x.classification_identifier, x.classification_property_id });
                });

            migrationBuilder.CreateTable(
                name: "ingest_state",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    last_offset = table.Column<long>(type: "bigint", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingest_state", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "node",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_node", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ontology_relation",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false),
                    domain_uri = table.Column<string>(type: "text", nullable: false),
                    range_uri = table.Column<string>(type: "text", nullable: false),
                    label = table.Column<string>(type: "text", nullable: true),
                    view_name = table.Column<string>(type: "text", nullable: false),
                    edge_type = table.Column<string>(type: "text", nullable: false),
                    subject_column = table.Column<string>(type: "text", nullable: false),
                    object_column = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_relation", x => new { x.ontology_id, x.property_uri, x.domain_uri, x.range_uri });
                });

            migrationBuilder.CreateTable(
                name: "pending_relation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_relation", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "projection_identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_projection_identity", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "visible_property",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    property_identifier = table.Column<string>(type: "text", nullable: false),
                    access_right = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_visible_property", x => new { x.user_group_id, x.use_case_id, x.classification_identifier, x.property_identifier });
                });

            migrationBuilder.CreateTable(
                name: "classification_property",
                columns: table => new
                {
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    property_identifier = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    column_name = table.Column<string>(type: "text", nullable: false),
                    data_type = table.Column<string>(type: "text", nullable: false),
                    enum_values = table.Column<string[]>(type: "text[]", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classification_property", x => new { x.classification_identifier, x.property_identifier });
                    table.ForeignKey(
                        name: "FK_classification_property_classification_classification_ident~",
                        column: x => x.classification_identifier,
                        principalTable: "classification",
                        principalColumn: "identifier",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_access_property_right",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    property_identifier = table.Column<string>(type: "text", nullable: false),
                    right = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_property_right", x => new { x.use_case_id, x.user_group_id, x.classification_identifier, x.property_identifier });
                    table.ForeignKey(
                        name: "FK_gaeco_access_property_right_gaeco_access_classification_rig~",
                        columns: x => new { x.use_case_id, x.user_group_id, x.classification_identifier },
                        principalTable: "gaeco_access_classification_rights",
                        principalColumns: new[] { "use_case_id", "user_group_id", "classification_identifier" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "node_property",
                columns: table => new
                {
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_identifier = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_node_property", x => new { x.node_id, x.property_identifier });
                    table.ForeignKey(
                        name: "FK_node_property_node_node_id",
                        column: x => x.node_id,
                        principalTable: "node",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_classification_view_name",
                table: "classification",
                column: "view_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "edge_object_idx",
                table: "edge",
                columns: new[] { "object_id", "property_uri" });

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_access_property_right_use_case_id_classification_iden~",
                table: "gaeco_access_property_right",
                columns: new[] { "use_case_id", "classification_identifier" });

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_access_user_group_path",
                table: "gaeco_access_user_group",
                column: "path");

            migrationBuilder.CreateIndex(
                name: "guideline_classification_class_idx",
                table: "guideline_classification",
                column: "classification_identifier");

            migrationBuilder.CreateIndex(
                name: "guideline_entry_property_idx",
                table: "guideline_entry",
                columns: new[] { "classification_identifier", "property_identifier" });

            migrationBuilder.CreateIndex(
                name: "node_class_idx",
                table: "node",
                column: "classification_identifier");

            migrationBuilder.CreateIndex(
                name: "node_name_trgm_idx",
                table: "node",
                column: "name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "node_prop_ident_idx",
                table: "node_property",
                column: "property_identifier");

            migrationBuilder.CreateIndex(
                name: "node_prop_value_trgm_idx",
                table: "node_property",
                column: "value")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ontology_relation_ends_idx",
                table: "ontology_relation",
                columns: new[] { "domain_uri", "range_uri" });

            migrationBuilder.CreateIndex(
                name: "ontology_relation_property_idx",
                table: "ontology_relation",
                column: "property_uri");

            migrationBuilder.CreateIndex(
                name: "ontology_relation_view_idx",
                table: "ontology_relation",
                column: "view_name");

            migrationBuilder.CreateIndex(
                name: "IX_pending_relation_subject_id_property_uri_object_id",
                table: "pending_relation",
                columns: new[] { "subject_id", "property_uri", "object_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "pending_relation_object_idx",
                table: "pending_relation",
                column: "object_id");

            migrationBuilder.CreateIndex(
                name: "visible_property_class_idx",
                table: "visible_property",
                columns: new[] { "use_case_id", "classification_identifier" });

            migrationBuilder.CreateIndex(
                name: "visible_property_lookup_idx",
                table: "visible_property",
                columns: new[] { "use_case_id", "classification_identifier", "property_identifier" });

            // ---------------------------------------------------------------------------------
            // The reader role and the row level security that makes it worth having.
            //
            // Raw SQL because Entity Framework has no modelling for roles, policies or session
            // functions - not because this part is an afterthought. It is the load-bearing half
            // of the schema: the service subscribes to every state topic it has access to and
            // merges them property by property, so what it stores is wider than any single use
            // case. These policies are the only thing between a caller and the rest of that union.
            //
            // The role is created without a login here. Giving it one is a credential rather
            // than a shape, so the password is set at startup from configuration - see
            // DatabaseBootstrapper.
            // ---------------------------------------------------------------------------------

            // The role has to exist before a policy can name it. NOLOGIN until the service grants
            // it one, so a database that has been migrated but never started is not reachable
            // with it.
            migrationBuilder.Sql("""
                DO $do$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mcp_reader') THEN
                    CREATE ROLE mcp_reader NOLOGIN;
                  END IF;
                END
                $do$;
                """);

            // Who is asking, and through which lens. Both read a setting rather than a column,
            // because neither is a property of the data: they are set per transaction from the
            // access token and the session, and a model writing a query has no way to reach them.
            //
            // An unset lens yields NULL, every comparison against it yields NULL, and the row drops
            // out. A tool that forgets to set the use case therefore returns nothing rather than
            // everything.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION current_groups() RETURNS uuid[] LANGUAGE sql STABLE AS $fn$
                  SELECT COALESCE(
                    string_to_array(current_setting('gaeco.user_groups', true), ',')::uuid[],
                    '{}'::uuid[])
                $fn$;
                """);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION current_use_case() RETURNS uuid LANGUAGE sql STABLE AS $fn$
                  SELECT NULLIF(current_setting('gaeco.use_case', true), '')::uuid
                $fn$;
                """);

            // No FORCE: the ingest connects as the owner and has to write past the policies. The
            // tools connect as mcp_reader, which owns nothing and therefore cannot.
            migrationBuilder.Sql("ALTER TABLE node          ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE node_property ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE edge          ENABLE ROW LEVEL SECURITY;");

            migrationBuilder.Sql("""
                CREATE POLICY node_visible ON node FOR SELECT TO mcp_reader
                USING (EXISTS (
                  SELECT 1 FROM visible_property vp
                   WHERE vp.use_case_id               = current_use_case()
                     AND vp.classification_identifier = node.classification_identifier
                     AND vp.user_group_id             = ANY (current_groups())
                ));
                """);

            migrationBuilder.Sql("""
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
                """);

            // An edge is visible when both of its ends are. The two EXISTS see only visible nodes,
            // because node applies its own policy underneath them - so an edge into something
            // invisible disappears by itself, and no third rule has to be kept in step with the
            // first two.
            migrationBuilder.Sql("""
                CREATE POLICY edge_visible ON edge FOR SELECT TO mcp_reader
                USING (
                  EXISTS (SELECT 1 FROM node WHERE node.id = edge.subject_id)
                  AND
                  EXISTS (SELECT 1 FROM node WHERE node.id = edge.object_id)
                );
                """);

            // What the reader may touch, and nothing else.
            //
            // visible_property is readable and carries no policy of its own. Not an oversight: a
            // policy expression is evaluated with the privileges of the querying role, so the role
            // has to be able to read the table its own policies resolve against. What it finds
            // there are its own grants, which tell it nothing it does not already have.
            //
            // The access projection (gaeco_access_classification_rights, gaeco_access_property_right,
            // gaeco_access_user_group, gaeco_access_checkpoint), guideline_classification,
            // guideline_entry and pending_relation are not granted at all. Those are the producer
            // side; the reader learns its rights through visible_property only.
            //
            // Neither is the use case projection (gaeco_usecase_use_case, gaeco_usecase_checkpoint).
            // It names every use case, including those the caller has no rights in; list_use_cases
            // reads the names as the owner and offers only the caller's own.
            // The database name is not known when this file is written, so it is read at apply
            // time. TEMPORARY is what lets a session materialise a handle.
            migrationBuilder.Sql("""
                DO $do$
                BEGIN
                  EXECUTE format('GRANT CONNECT, TEMPORARY ON DATABASE %I TO mcp_reader', current_database());
                END
                $do$;
                """);

            // The tables above exist before the default privileges below, so the reader's tables are
            // granted explicitly.
            migrationBuilder.Sql("""
                GRANT USAGE ON SCHEMA public TO mcp_reader;

                GRANT SELECT ON node, node_property, edge TO mcp_reader;
                GRANT SELECT ON visible_property          TO mcp_reader;
                GRANT SELECT ON classification, classification_property, ontology_relation TO mcp_reader;
                GRANT SELECT ON ingest_state              TO mcp_reader;
                GRANT SELECT ON projection_identity       TO mcp_reader;

                GRANT EXECUTE ON FUNCTION current_groups()   TO mcp_reader;
                GRANT EXECUTE ON FUNCTION current_use_case() TO mcp_reader;
                """);

            // Revoked by ReaderGrantsOnViewsOnly: the generated views carry their own grant.
            migrationBuilder.Sql(
                "ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT ON TABLES TO mcp_reader;");

            // There is deliberately no default_transaction_read_only here, although it looks like
            // free insurance. It is not compatible with handles: a read-only transaction refuses
            // CREATE TEMP TABLE, which is how an intermediate result is kept server-side. The
            // alternative would be to switch the flag off for exactly the transaction that runs
            // the model's own SQL, which is the least honest arrangement available.
            //
            // What makes this login unable to write is that it owns nothing and holds no privilege
            // beyond the SELECT grants above. That is checked by a test against a real database
            // rather than assumed.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Inverse of the row level security part of Up. The policies go before the functions they
            // call.
            migrationBuilder.Sql("DROP POLICY IF EXISTS edge_visible          ON edge;");
            migrationBuilder.Sql("DROP POLICY IF EXISTS node_property_visible ON node_property;");
            migrationBuilder.Sql("DROP POLICY IF EXISTS node_visible          ON node;");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS current_use_case();");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS current_groups();");

            // The role, its database grant and the default privileges are left in place. Dropping
            // the role would fail wherever an object still depends on it, and a rollback that
            // fails halfway is worse than a role nobody uses.

            migrationBuilder.DropTable(
                name: "classification_property");

            migrationBuilder.DropTable(
                name: "edge");

            migrationBuilder.DropTable(
                name: "gaeco_access_checkpoint");

            migrationBuilder.DropTable(
                name: "gaeco_access_property_right");

            migrationBuilder.DropTable(
                name: "gaeco_access_user_group");

            migrationBuilder.DropTable(
                name: "gaeco_usecase_checkpoint");

            migrationBuilder.DropTable(
                name: "gaeco_usecase_use_case");

            migrationBuilder.DropTable(
                name: "guideline_classification");

            migrationBuilder.DropTable(
                name: "guideline_entry");

            migrationBuilder.DropTable(
                name: "ingest_state");

            migrationBuilder.DropTable(
                name: "node_property");

            migrationBuilder.DropTable(
                name: "ontology_relation");

            migrationBuilder.DropTable(
                name: "pending_relation");

            migrationBuilder.DropTable(
                name: "projection_identity");

            migrationBuilder.DropTable(
                name: "visible_property");

            migrationBuilder.DropTable(
                name: "classification");

            migrationBuilder.DropTable(
                name: "gaeco_access_classification_rights");

            migrationBuilder.DropTable(
                name: "node");
        }
    }
}
