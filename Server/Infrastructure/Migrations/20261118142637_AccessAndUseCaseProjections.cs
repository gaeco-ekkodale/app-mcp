using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccessAndUseCaseProjections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The projections of the access rights, user groups and use cases change their tables,
            // and the service topics their keys. Without an identity the service clears every
            // projection on its next start and reads all topics again (ProjectionIdentityProvider);
            // the tables changed here are emptied first so the new columns need no values.
            migrationBuilder.Sql("DELETE FROM projection_identity;");
            migrationBuilder.Sql(
                """
                TRUNCATE gaeco_access_classification_rights, gaeco_access_property_right,
                         gaeco_access_user_group, gaeco_access_checkpoint, visible_property,
                         gaeco_usecase_use_case, gaeco_usecase_checkpoint;
                """);

            migrationBuilder.DropTable(
                name: "gaeco_access_property_right");

            migrationBuilder.DropPrimaryKey(
                name: "PK_gaeco_usecase_checkpoint",
                table: "gaeco_usecase_checkpoint");

            migrationBuilder.DropPrimaryKey(
                name: "PK_gaeco_access_checkpoint",
                table: "gaeco_access_checkpoint");

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "gaeco_usecase_use_case",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.AddColumn<long>(
                name: "generation",
                table: "gaeco_usecase_use_case",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AlterColumn<string>(
                name: "topic_id",
                table: "gaeco_usecase_checkpoint",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "topic",
                table: "gaeco_usecase_checkpoint",
                type: "text",
                nullable: false,
                collation: "C",
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<long>(
                name: "generation",
                table: "gaeco_usecase_checkpoint",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "rebuilding",
                table: "gaeco_usecase_checkpoint",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "path",
                table: "gaeco_access_user_group",
                type: "text",
                nullable: false,
                collation: "C",
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "gaeco_access_user_group",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "generation",
                table: "gaeco_access_user_group",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "gaeco_access_classification_rights",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "classification_identifier",
                table: "gaeco_access_classification_rights",
                type: "text",
                nullable: false,
                collation: "C",
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<long>(
                name: "generation",
                table: "gaeco_access_classification_rights",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "properties",
                table: "gaeco_access_classification_rights",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AlterColumn<string>(
                name: "topic_id",
                table: "gaeco_access_checkpoint",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "topic",
                table: "gaeco_access_checkpoint",
                type: "text",
                nullable: false,
                collation: "C",
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<long>(
                name: "generation",
                table: "gaeco_access_checkpoint",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "rebuilding",
                table: "gaeco_access_checkpoint",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddPrimaryKey(
                name: "PK_gaeco_usecase_checkpoint",
                table: "gaeco_usecase_checkpoint",
                columns: new[] { "topic", "partition" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_gaeco_access_checkpoint",
                table: "gaeco_access_checkpoint",
                columns: new[] { "topic", "partition" });

            migrationBuilder.CreateTable(
                name: "gaeco_access_classification_rights_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_classification_rights_rebuild", x => new { x.use_case_id, x.user_group_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "gaeco_access_user_group_rebuild",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_access_user_group_rebuild", x => x.user_group_id);
                });

            migrationBuilder.CreateTable(
                name: "gaeco_usecase_use_case_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gaeco_usecase_use_case_rebuild", x => x.use_case_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_access_classification_rights_classification_identifier",
                table: "gaeco_access_classification_rights",
                column: "classification_identifier");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gaeco_access_classification_rights_rebuild");

            migrationBuilder.DropTable(
                name: "gaeco_access_user_group_rebuild");

            migrationBuilder.DropTable(
                name: "gaeco_usecase_use_case_rebuild");

            migrationBuilder.DropPrimaryKey(
                name: "PK_gaeco_usecase_checkpoint",
                table: "gaeco_usecase_checkpoint");

            migrationBuilder.DropIndex(
                name: "IX_gaeco_access_classification_rights_classification_identifier",
                table: "gaeco_access_classification_rights");

            migrationBuilder.DropPrimaryKey(
                name: "PK_gaeco_access_checkpoint",
                table: "gaeco_access_checkpoint");

            migrationBuilder.DropColumn(
                name: "generation",
                table: "gaeco_usecase_use_case");

            migrationBuilder.DropColumn(
                name: "generation",
                table: "gaeco_usecase_checkpoint");

            migrationBuilder.DropColumn(
                name: "rebuilding",
                table: "gaeco_usecase_checkpoint");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "gaeco_access_user_group");

            migrationBuilder.DropColumn(
                name: "generation",
                table: "gaeco_access_user_group");

            migrationBuilder.DropColumn(
                name: "generation",
                table: "gaeco_access_classification_rights");

            migrationBuilder.DropColumn(
                name: "properties",
                table: "gaeco_access_classification_rights");

            migrationBuilder.DropColumn(
                name: "generation",
                table: "gaeco_access_checkpoint");

            migrationBuilder.DropColumn(
                name: "rebuilding",
                table: "gaeco_access_checkpoint");

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "gaeco_usecase_use_case",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "topic_id",
                table: "gaeco_usecase_checkpoint",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "topic",
                table: "gaeco_usecase_checkpoint",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldCollation: "C");

            migrationBuilder.AlterColumn<string>(
                name: "path",
                table: "gaeco_access_user_group",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldCollation: "C");

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "gaeco_access_classification_rights",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "classification_identifier",
                table: "gaeco_access_classification_rights",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldCollation: "C");

            migrationBuilder.AlterColumn<string>(
                name: "topic_id",
                table: "gaeco_access_checkpoint",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "topic",
                table: "gaeco_access_checkpoint",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldCollation: "C");

            migrationBuilder.AddPrimaryKey(
                name: "PK_gaeco_usecase_checkpoint",
                table: "gaeco_usecase_checkpoint",
                columns: new[] { "consumer_group", "topic", "partition" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_gaeco_access_checkpoint",
                table: "gaeco_access_checkpoint",
                columns: new[] { "consumer_group", "topic", "partition" });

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

            migrationBuilder.CreateIndex(
                name: "IX_gaeco_access_property_right_use_case_id_classification_iden~",
                table: "gaeco_access_property_right",
                columns: new[] { "use_case_id", "classification_identifier" });
        }
    }
}
