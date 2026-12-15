using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuidelineAndOntologyProjections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gaeco_guideline_checkpoint",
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
                    table.PrimaryKey("PK_gaeco_guideline_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_classification",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    parent = table.Column<string>(type: "text", nullable: true),
                    children = table.Column<string>(type: "jsonb", nullable: true),
                    property_count = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_classification", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_classification_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    position = table.Column<int>(type: "integer", nullable: false),
                    id = table.Column<string>(type: "text", nullable: true),
                    identifier = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    is_required = table.Column<bool>(type: "boolean", nullable: false),
                    is_readonly = table.Column<bool>(type: "boolean", nullable: false),
                    sort_number = table.Column<int>(type: "integer", nullable: false),
                    default_value = table.Column<string>(type: "text", nullable: true),
                    reference = table.Column<string>(type: "text", nullable: true),
                    property_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    property_set_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    unkeyed_property = table.Column<string>(type: "jsonb", nullable: true),
                    unkeyed_property_set = table.Column<string>(type: "jsonb", nullable: true),
                    has_assignment = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_id = table.Column<string>(type: "text", nullable: true),
                    assignment_kind = table.Column<string>(type: "text", nullable: true),
                    assignment_min = table.Column<string>(type: "text", nullable: true),
                    assignment_min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_max = table.Column<string>(type: "text", nullable: true),
                    assignment_max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_selected_enum_id = table.Column<string>(type: "text", nullable: true),
                    assignment_free_text_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    has_assignment_parent = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_parent_classification_identifier = table.Column<string>(type: "text", nullable: true),
                    assignment_parent_classification_property_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_classification_property", x => new { x.guideline_id, x.classification_identifier, x.position });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_classification_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    property_identifiers = table.Column<string[]>(type: "text[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_classification_rebuild", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_guideline",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    schema_version = table.Column<string>(type: "text", nullable: true),
                    guideline_element_id = table.Column<string>(type: "text", nullable: true),
                    guideline_identifier = table.Column<string>(type: "text", nullable: true),
                    guideline_name = table.Column<string>(type: "text", nullable: true),
                    guideline_description = table.Column<string>(type: "text", nullable: true),
                    guideline_definition = table.Column<string>(type: "text", nullable: true),
                    guideline_status = table.Column<string>(type: "text", nullable: true),
                    guideline_version = table.Column<string>(type: "text", nullable: true),
                    domain_id = table.Column<string>(type: "text", nullable: true),
                    domain_identifier = table.Column<string>(type: "text", nullable: true),
                    domain_name = table.Column<string>(type: "text", nullable: true),
                    domain_description = table.Column<string>(type: "text", nullable: true),
                    domain_definition = table.Column<string>(type: "text", nullable: true),
                    domain_status = table.Column<string>(type: "text", nullable: true),
                    domain_version = table.Column<string>(type: "text", nullable: true),
                    complex_data = table.Column<string>(type: "jsonb", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    publication_version = table.Column<long>(type: "bigint", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_guideline", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_guideline_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_guideline_rebuild", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    storage_type = table.Column<string>(type: "text", nullable: true),
                    unit_type = table.Column<string>(type: "text", nullable: true),
                    unit_abbreviation = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    min = table.Column<string>(type: "text", nullable: true),
                    min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    max = table.Column<string>(type: "text", nullable: true),
                    max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    enums = table.Column<string>(type: "jsonb", nullable: true),
                    item = table.Column<string>(type: "jsonb", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: false),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_property", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_property_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_property_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_property_set",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_property_set", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_guideline_property_set_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_guideline_property_set_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_checkpoint",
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
                    table.PrimaryKey("PK_gaeco_ontology_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_class",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_class", x => new { x.ontology_id, x.uri });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_ontology",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_ontology", x => x.ontology_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_ontology_rebuild",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_ontology_rebuild", x => x.ontology_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_predicate",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_predicate", x => new { x.ontology_id, x.uri });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_relation_class",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    role = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    class_uri = table.Column<string>(type: "text", nullable: false, collation: "C")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_relation_class", x => new { x.ontology_id, x.property_uri, x.role, x.class_uri });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_ontology_subclass_of",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    parent_uri = table.Column<string>(type: "text", nullable: false, collation: "C")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_ontology_subclass_of", x => new { x.ontology_id, x.class_uri, x.parent_uri });
                });

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_guideline_classification_identifier",
                table: "gaeco_guideline_classification",
                column: "identifier");

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_ontology_class_uri",
                table: "gaeco_ontology_class",
                column: "uri");

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_ontology_relation_class_class_uri_role",
                table: "gaeco_ontology_relation_class",
                columns: new[] { "class_uri", "role" });

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_ontology_subclass_of_class_uri",
                table: "gaeco_ontology_subclass_of",
                column: "class_uri");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gaeco_guideline_checkpoint");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_classification");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_classification_property");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_classification_rebuild");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_guideline");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_guideline_rebuild");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_property");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_property_references");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_property_set");

            migrationBuilder.DropTable(
                name: "gaeco_guideline_property_set_references");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_checkpoint");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_class");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_ontology");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_ontology_rebuild");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_predicate");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_relation_class");

            migrationBuilder.DropTable(
                name: "gaeco_ontology_subclass_of");
        }
    }
}
