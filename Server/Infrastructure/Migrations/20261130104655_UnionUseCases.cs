using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnionUseCases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "union_use_case",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_union_use_case", x => x.use_case_id);
                });

            // The union so far was built from every use case with rows.
            migrationBuilder.Sql("""
                INSERT INTO union_use_case (use_case_id)
                SELECT use_case_id FROM graph_node
                UNION
                SELECT use_case_id FROM graph_relation;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "union_use_case");
        }
    }
}
