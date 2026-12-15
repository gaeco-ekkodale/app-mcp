using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Mcp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReaderLens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The lens of each reader connection, keyed by its backend pid. Only the owner writes it,
            // before every tool call; mcp_reader has no grant on it. A session variable would not do:
            // set_config is open to every role, so the caller's own statement could change it.
            migrationBuilder.Sql("""
                CREATE TABLE reader_lens (
                  pid            integer     PRIMARY KEY,
                  use_case_id    uuid,
                  user_group_ids uuid[]      NOT NULL,
                  written_at     timestamptz NOT NULL DEFAULT now()
                );

                REVOKE ALL ON reader_lens FROM PUBLIC, mcp_reader;
                """);

            // SECURITY DEFINER, so the reader can learn its own lens without a grant on the table.
            // The table is schema-qualified and the search path fixed, so nothing the reader creates
            // (a temporary table of the same name) is read instead. No row yields no groups and no
            // use case, and every policy fails closed.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION current_groups() RETURNS uuid[]
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
                  SELECT COALESCE(
                    (SELECT l.user_group_ids FROM public.reader_lens l WHERE l.pid = pg_backend_pid()),
                    '{}'::uuid[])
                $fn$;

                CREATE OR REPLACE FUNCTION current_use_case() RETURNS uuid
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $fn$
                  SELECT l.use_case_id FROM public.reader_lens l WHERE l.pid = pg_backend_pid()
                $fn$;

                REVOKE ALL ON FUNCTION current_groups(), current_use_case() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION current_groups(), current_use_case() TO mcp_reader;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION current_groups() RETURNS uuid[]
                LANGUAGE sql STABLE SECURITY INVOKER AS $fn$
                  SELECT COALESCE(
                    string_to_array(current_setting('gaeco.user_groups', true), ',')::uuid[],
                    '{}'::uuid[])
                $fn$;

                CREATE OR REPLACE FUNCTION current_use_case() RETURNS uuid
                LANGUAGE sql STABLE SECURITY INVOKER AS $fn$
                  SELECT NULLIF(current_setting('gaeco.use_case', true), '')::uuid
                $fn$;

                GRANT EXECUTE ON FUNCTION current_groups(), current_use_case() TO PUBLIC;

                DROP TABLE reader_lens;
                """);
        }
    }
}
