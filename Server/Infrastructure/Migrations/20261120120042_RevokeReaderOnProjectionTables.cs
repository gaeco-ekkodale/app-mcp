using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RevokeReaderOnProjectionTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The tables the projection packages added after InitialCreate received SELECT for
            // mcp_reader through its default privileges. graph_node holds every node of every use
            // case without row level security, so the model's own SQL could read past the rights.
            // The producer side is revoked, as InitialCreate asks of every new table.
            migrationBuilder.Sql("""
                REVOKE ALL ON graph_node, graph_relation, graph_batch, graph_checkpoint,
                              graph_node_rebuild, graph_relation_rebuild,
                              gaeco_access_classification_rights_rebuild, gaeco_access_user_group_rebuild,
                              gaeco_usecase_use_case_rebuild
                  FROM mcp_reader;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to restore: the grants were never meant to exist.
        }
    }
}
