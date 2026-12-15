// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain;
using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Infrastructure.Options;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.Options;

using Npgsql;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The layer the whole design rests on: what the database returns to whom.
/// </summary>
/// <remarks>
/// This service merges every use case state topic into one set of rows, so what it stores is wider
/// than any single caller is entitled to. These policies are the only thing between a caller and
/// the rest of that union - which makes this file the one that has to be right.
/// </remarks>
[Collection("postgres")]
public class RowLevelSecurityTests(PostgresFixture fixture)
{
    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherUseCase = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Visitors = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

    private static readonly Guid Building = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid Site = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string SiteClass = "https://ibpdi.datacat.org/class/Site";
    private const string HasBuilding = "https://ibpdi.datacat.org/property/hasBuilding";
    private const string NameProperty = "https://ibpdi.datacat.org/property/Name";
    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";

    /// <summary>
    /// Both groups may read the name; only the planners may read the area.
    /// </summary>
    private async Task SeedAsync()
    {
        await fixture.ExecuteAsync($"""
            DELETE FROM visible_property;
            DELETE FROM node;

            INSERT INTO node (id, classification_identifier, name, updated_at)
            VALUES ('{Building}', '{BuildingClass}', 'Hauptgebäude Ost', now());

            INSERT INTO node_property (node_id, classification_identifier, property_identifier, value) VALUES
              ('{Building}', '{BuildingClass}', '{NameProperty}', 'Hauptgebäude Ost'),
              ('{Building}', '{BuildingClass}', '{AreaProperty}', '4200');

            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Planners}', '{UseCase}', '{BuildingClass}', '{NameProperty}', 2),
              ('{Planners}', '{UseCase}', '{BuildingClass}', '{AreaProperty}', 2),
              ('{Visitors}', '{UseCase}', '{BuildingClass}', '{NameProperty}', 2);

            DROP VIEW IF EXISTS v_building CASCADE;
            CREATE VIEW v_building WITH (security_invoker = true) AS
            SELECT n.id,
                   n.name,
                   MAX(p.value) FILTER (WHERE p.property_identifier = '{AreaProperty}')::text::numeric
                     AS gross_floor_area
              FROM node n
              LEFT JOIN node_property p ON p.node_id = n.id
             WHERE n.classification_identifier = '{BuildingClass}'
             GROUP BY n.id, n.name;

            GRANT SELECT ON v_building TO mcp_reader;
            """);
    }

    [Fact]
    public async Task A_group_without_the_right_sees_the_property_as_null()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        var planner = await ReadAsync(Planners, UseCase, "SELECT gross_floor_area FROM v_building");
        planner.ShouldHaveSingleItem().ShouldNotBeNull();

        var visitor = await ReadAsync(Visitors, UseCase, "SELECT gross_floor_area FROM v_building");
        visitor.ShouldHaveSingleItem().ShouldBeNull();
    }

    /// <summary>
    /// The case a filter on the result cannot catch.
    /// </summary>
    /// <remarks>
    /// A count has no columns to inspect on the way out. If the policy did not apply, this would
    /// come back as one for both groups and nothing downstream could tell that it was wrong.
    /// </remarks>
    [Fact]
    public async Task An_aggregate_over_a_forbidden_property_counts_nothing()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        var planner = await ReadAsync(
            Planners, UseCase, "SELECT count(gross_floor_area) FROM v_building");
        Convert.ToInt64(planner[0]).ShouldBe(1);

        var visitor = await ReadAsync(
            Visitors, UseCase, "SELECT count(gross_floor_area) FROM v_building");
        Convert.ToInt64(visitor[0]).ShouldBe(0);
    }

    /// <summary>
    /// The other case a filter on the result cannot catch.
    /// </summary>
    /// <remarks>
    /// A WHERE on a property you may not read leaks through which rows come back rather than
    /// through what is in them. A forbidden property is NULL, so the predicate matches nothing -
    /// the answer is empty rather than wrong.
    /// </remarks>
    [Fact]
    public async Task A_filter_on_a_forbidden_property_matches_nothing()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        var planner = await ReadAsync(
            Planners, UseCase, "SELECT count(*) FROM v_building WHERE gross_floor_area > 4000");
        Convert.ToInt64(planner[0]).ShouldBe(1);

        var visitor = await ReadAsync(
            Visitors, UseCase, "SELECT count(*) FROM v_building WHERE gross_floor_area > 4000");
        Convert.ToInt64(visitor[0]).ShouldBe(0);
    }

    /// <summary>
    /// A lens the caller has no rights under shows nothing, even though the rows are there.
    /// </summary>
    [Fact]
    public async Task A_use_case_without_rights_sees_no_rows_at_all()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        var rows = await ReadAsync(Planners, OtherUseCase, "SELECT count(*) FROM v_building");
        Convert.ToInt64(rows[0]).ShouldBe(0);
    }

    /// <summary>
    /// Forgetting to set the lens fails closed.
    /// </summary>
    /// <remarks>
    /// The direction an error of this kind has to fail in: an unset use case yields NULL, every
    /// comparison against it yields NULL, and the row drops out. A tool with a bug returns nothing
    /// rather than everything.
    /// </remarks>
    [Fact]
    public async Task Without_a_use_case_nothing_is_visible()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var connection = await OpenReaderAsync();
        await WriteLensAsync(connection, null, Planners);

        await using var command = new NpgsqlCommand("SELECT count(*) FROM v_building", connection);

        Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    /// <summary>
    /// The reader cannot write, whatever it is asked to do.
    /// </summary>
    /// <remarks>
    /// This, not the statement guard, is what makes the service read-only. The guard produces a
    /// better error message a moment earlier; this produces the guarantee.
    /// </remarks>
    [Fact]
    public async Task The_reader_login_cannot_write()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var connection = await OpenReaderAsync();

        await using var command = new NpgsqlCommand(
            $"DELETE FROM node WHERE id = '{Building}'", connection);

        var attempt = async () => await command.ExecuteNonQueryAsync();

        await attempt.ShouldThrowAsync<PostgresException>();
    }

    /// <summary>
    /// A building and its site, joined by an edge. The planners may read the name of both, the area
    /// of the building only; the visitors may read the building and nothing of the site.
    /// </summary>
    private async Task SeedTwoClassificationsAsync()
    {
        await SeedAsync();

        await fixture.ExecuteAsync($"""
            INSERT INTO node (id, classification_identifier, name, updated_at)
            VALUES ('{Site}', '{SiteClass}', 'Campus Nord', now());

            INSERT INTO node_property (node_id, classification_identifier, property_identifier, value) VALUES
              ('{Site}', '{SiteClass}', '{NameProperty}', 'Campus Nord'),
              ('{Site}', '{SiteClass}', '{AreaProperty}', '4200');

            INSERT INTO edge (subject_id, property_uri, object_id, subject_classification, object_classification)
            VALUES ('{Site}', '{HasBuilding}', '{Building}', '{SiteClass}', '{BuildingClass}');

            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES ('{Planners}', '{UseCase}', '{SiteClass}', '{NameProperty}', 2);
            """);
    }

    /// <summary>
    /// A right names a classification and a property together. The area is readable on the
    /// building, which does not open the same property on the site.
    /// </summary>
    [Fact]
    public async Task A_property_right_holds_for_its_own_classification_only()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedTwoClassificationsAsync();

        var areas = await ReadAsync(
            Planners, UseCase, $"SELECT node_id FROM node_property WHERE property_identifier = '{AreaProperty}'");

        areas.ShouldHaveSingleItem().ShouldBe(Building);

        var names = await ReadAsync(
            Planners, UseCase, $"SELECT count(*) FROM node_property WHERE property_identifier = '{NameProperty}'");

        Convert.ToInt64(names[0]).ShouldBe(2);
    }

    /// <summary>
    /// A pattern match cannot use an index under the policies, and it must not get past them either.
    /// </summary>
    [Fact]
    public async Task A_text_search_finds_only_readable_values()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedTwoClassificationsAsync();

        const string search = "SELECT count(*) FROM node_property WHERE value ILIKE '%420%'";

        Convert.ToInt64((await ReadAsync(Planners, UseCase, search))[0]).ShouldBe(1);
        Convert.ToInt64((await ReadAsync(Visitors, UseCase, search))[0]).ShouldBe(0);
        Convert.ToInt64((await ReadAsync(Planners, OtherUseCase, search))[0]).ShouldBe(0);
    }

    /// <summary>
    /// The site does not exist for the visitors, and neither does the edge that leads to it.
    /// </summary>
    [Fact]
    public async Task An_edge_disappears_with_either_of_its_ends()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedTwoClassificationsAsync();

        const string edges = "SELECT count(*) FROM edge";
        const string nodes = "SELECT count(*) FROM node";

        Convert.ToInt64((await ReadAsync(Planners, UseCase, edges))[0]).ShouldBe(1);
        Convert.ToInt64((await ReadAsync(Visitors, UseCase, edges))[0]).ShouldBe(0);
        Convert.ToInt64((await ReadAsync(Visitors, UseCase, nodes))[0]).ShouldBe(1);
    }

    /// <summary>
    /// The node and edge policies read the classifications of visible_property, which follow every
    /// change to it: when the last right on a classification goes, its nodes go with it.
    /// </summary>
    [Fact]
    public async Task Withdrawing_the_last_property_right_hides_the_node()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedTwoClassificationsAsync();

        const string sites = "SELECT count(*) FROM node WHERE name = 'Campus Nord'";
        Convert.ToInt64((await ReadAsync(Planners, UseCase, sites))[0]).ShouldBe(1);

        await fixture.ExecuteAsync(
            $"DELETE FROM visible_property WHERE classification_identifier = '{SiteClass}';");

        Convert.ToInt64((await ReadAsync(Planners, UseCase, sites))[0]).ShouldBe(0);
        Convert.ToInt64((await ReadAsync(Planners, UseCase, "SELECT count(*) FROM edge"))[0]).ShouldBe(0);

        await fixture.ExecuteAsync("TRUNCATE visible_property;");

        Convert.ToInt64((await ReadAsync(Planners, UseCase, "SELECT count(*) FROM node"))[0]).ShouldBe(0);
        await AssertScalarAsync("SELECT count(*) FROM visible_classification", 0);
    }

    /// <summary>
    /// The policies decide on the classification stored with a property or an edge. The database
    /// does not accept one that differs from the node's.
    /// </summary>
    [Fact]
    public async Task The_classification_on_a_property_or_edge_is_always_the_nodes()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedTwoClassificationsAsync();

        var property = async () => await fixture.ExecuteAsync($"""
            INSERT INTO node_property (node_id, classification_identifier, property_identifier, value)
            VALUES ('{Site}', '{BuildingClass}', 'https://ibpdi.datacat.org/property/Height', '1');
            """);

        (await property.ShouldThrowAsync<PostgresException>()).SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);

        var edge = async () => await fixture.ExecuteAsync($"""
            INSERT INTO edge (subject_id, property_uri, object_id, subject_classification, object_classification)
            VALUES ('{Building}', '{HasBuilding}', '{Site}', '{BuildingClass}', '{BuildingClass}');
            """);

        (await edge.ShouldThrowAsync<PostgresException>()).SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);

        var reclassify = async () => await fixture.ExecuteAsync(
            $"UPDATE node SET classification_identifier = '{BuildingClass}' WHERE id = '{Site}';");

        (await reclassify.ShouldThrowAsync<PostgresException>()).SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);

        await fixture.ExecuteAsync($"DELETE FROM node WHERE id = '{Site}';");
        await AssertScalarAsync($"SELECT count(*) FROM node_property WHERE node_id = '{Site}'", 0);
        await AssertScalarAsync("SELECT count(*) FROM edge", 0);
    }

    /// <summary>
    /// A table that a later migration or a package update creates is closed to the reader until it
    /// is granted explicitly.
    /// </summary>
    [Fact]
    public async Task A_table_created_after_the_migrations_is_not_granted()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await fixture.ExecuteAsync("CREATE TABLE IF NOT EXISTS added_later (id int);");

        await using var connection = await OpenReaderAsync();
        await using var command = new NpgsqlCommand("SELECT * FROM added_later", connection);

        var thrown = await Should.ThrowAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync());
        thrown.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    /// <summary>
    /// A handle holds only what the query that filled it was allowed to see.
    /// </summary>
    /// <remarks>
    /// Which is why a later step cannot use one to reach further than the first: the identifiers in
    /// it went through the policies on the way in.
    /// </remarks>
    [Fact]
    public async Task A_handle_carries_only_visible_rows()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        var query = new QueryOptions { MaxHandleRows = 1000, PreviewRows = 5 };

        await using var session = await OpenSessionAsync(query);

        var visitor = new CallerContext("v", "session-1", [Visitors], UseCase);

        var (handle, _, _) = await session.QueryIntoHandleAsync(
            visitor,
            "SELECT id FROM v_building WHERE gross_floor_area > 4000",
            "A",
            5,
            cancellationToken: CancellationToken.None);

        // The visitor cannot read the area, so the filter matched nothing - and the handle is empty
        // rather than holding an id the next step could have resolved.
        handle.RowCount.ShouldBe(0);
    }

    /// <summary>
    /// The caller's own statement cannot change the lens it runs under.
    /// </summary>
    /// <remarks>
    /// <c>set_config</c> is callable by every role. A statement that sets the groups to every group
    /// in <c>visible_classification</c>, or the use case to another one, still sees what the lens
    /// written for the session shows: the visitors may not read the area, and in the other use case
    /// nothing at all.
    /// </remarks>
    [Theory]
    [InlineData("gaeco.user_groups")]
    [InlineData("gaeco.use_case")]
    public async Task A_statement_cannot_widen_its_own_lens(string setting)
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var session = await OpenSessionAsync(new QueryOptions());

        var lens = setting == "gaeco.user_groups"
            ? new CallerContext("v", "session-lens", [Visitors], UseCase)
            : new CallerContext("p", "session-lens", [Planners], OtherUseCase);

        var value = setting == "gaeco.user_groups"
            ? "(SELECT string_agg(DISTINCT user_group_id::text, ',') FROM visible_classification)"
            : $"'{UseCase}'";

        var bypass =
            $"SELECT n.value FROM (SELECT set_config('{setting}', {value}, true) g OFFSET 0) s " +
            "CROSS JOIN LATERAL (SELECT value FROM node_property " +
            $"WHERE s.g IS NOT NULL AND property_identifier = '{AreaProperty}' OFFSET 0) n";

        var (_, rows, _) = await session.QueryAsync(
            lens, bypass, 10, cancellationToken: TestContext.Current.CancellationToken);

        rows.ShouldBeEmpty();
    }

    /// <summary>
    /// The lens is written per call: the same session reads under the lens of each call.
    /// </summary>
    [Fact]
    public async Task Each_call_reads_under_its_own_lens()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var session = await OpenSessionAsync(new QueryOptions());

        const string areas = "SELECT count(gross_floor_area) FROM v_building";
        var cancel = TestContext.Current.CancellationToken;

        var planner = new CallerContext("p", "session-calls", [Planners], UseCase);
        var visitor = new CallerContext("v", "session-calls", [Visitors], UseCase);
        var otherUseCase = new CallerContext("p", "session-calls", [Planners], OtherUseCase);

        Convert.ToInt64((await session.QueryAsync(planner, areas, 10, cancellationToken: cancel)).Rows[0][0]).ShouldBe(1);
        Convert.ToInt64((await session.QueryAsync(visitor, areas, 10, cancellationToken: cancel)).Rows[0][0]).ShouldBe(0);
        Convert.ToInt64((await session.QueryAsync(otherUseCase, "SELECT count(*) FROM node", 10, cancellationToken: cancel)).Rows[0][0]).ShouldBe(0);
        Convert.ToInt64((await session.QueryAsync(planner, areas, 10, cancellationToken: cancel)).Rows[0][0]).ShouldBe(1);
    }

    /// <summary>
    /// The reader can neither read nor write the lenses.
    /// </summary>
    [Fact]
    public async Task The_reader_cannot_touch_the_lenses()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");

        await using var connection = await OpenReaderAsync();

        foreach (var sql in new[]
                 {
                     "SELECT * FROM reader_lens",
                     $"INSERT INTO reader_lens (pid, use_case_id, user_group_ids) VALUES (pg_backend_pid(), '{UseCase}', ARRAY['{Planners}']::uuid[])"
                 })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var thrown = await Should.ThrowAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync());
            thrown.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        }
    }

    /// <summary>
    /// A mistake in the caller's own statement comes back in full.
    /// </summary>
    /// <remarks>
    /// Without the message, a model has no move except to send the same query again. With it, the
    /// next turn is a correction.
    /// </remarks>
    [Fact]
    public async Task A_bad_statement_is_reported_with_enough_to_fix_it()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var session = await OpenSessionAsync(new QueryOptions());

        var caller = new CallerContext("p", "session-err", [Planners], UseCase);

        var attempt = async () => await session.QueryAsync(
            caller, "SELECT floor_area FROM v_building", 10, cancellationToken: CancellationToken.None);

        var thrown = await attempt.ShouldThrowAsync<QueryRejectedException>();
        thrown.Reason.ShouldBe(QueryRejection.BadStatement);
        thrown.Message.ShouldContain("floor_area", Case.Sensitive);
    }

    /// <summary>
    /// A table the reader has no grant on comes back as a refusal that gives nothing away.
    /// </summary>
    /// <remarks>
    /// The wording matters as much as the refusal. "permission denied for table
    /// gaeco_access_classification_rights" confirms that the table exists, which is the one thing a
    /// caller who may not read it should not be able to establish.
    /// <para/>
    /// The access projection is the case that matters most: it holds the rights of every group, and
    /// the reader learns its own through <c>visible_property</c> only. The use case projection names
    /// use cases the caller has no rights in. The graph projection holds every node of every use
    /// case without row level security; the reader sees the graph through <c>node</c> only.
    /// </remarks>
    [Theory]
    [InlineData("graph_node")]
    [InlineData("graph_relation")]
    [InlineData("graph_batch")]
    [InlineData("graph_checkpoint")]
    [InlineData("gaeco_access_classification_rights_rebuild")]
    [InlineData("gaeco_access_user_group_rebuild")]
    [InlineData("gaeco_usecase_use_case_rebuild")]
    [InlineData("gaeco_access_classification_rights")]
    [InlineData("gaeco_access_checkpoint")]
    [InlineData("gaeco_access_user_group")]
    [InlineData("gaeco_usecase_use_case")]
    [InlineData("gaeco_usecase_checkpoint")]
    [InlineData("guideline_entry")]
    public async Task A_table_outside_the_grant_is_refused_without_confirming_it_exists(string table)
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var session = await OpenSessionAsync(new QueryOptions());

        var caller = new CallerContext("p", "session-denied", [Planners], UseCase);

        var attempt = async () => await session.QueryAsync(
            caller, $"SELECT * FROM {table}", 10, cancellationToken: CancellationToken.None);

        var thrown = await attempt.ShouldThrowAsync<QueryRejectedException>();
        thrown.Reason.ShouldBe(QueryRejection.NotPermitted);
        thrown.Message.ShouldNotContain(table, Case.Sensitive);
    }

    private async Task<List<object?>> ReadAsync(Guid group, Guid useCase, string sql)
    {
        await using var connection = await OpenReaderAsync();
        await WriteLensAsync(connection, useCase, group);

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var values = new List<object?>();

        while (await reader.ReadAsync())
        {
            for (var i = 0; i < reader.FieldCount; i++)
                values.Add(reader.IsDBNull(i) ? null : reader.GetValue(i));
        }

        return values;
    }

    private async Task AssertScalarAsync(string sql, long expected)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);
        Convert.ToInt64(await command.ExecuteScalarAsync()).ShouldBe(expected);
    }

    private Task<ReaderSession> OpenSessionAsync(QueryOptions query) =>
        ReaderSession.OpenAsync(
            fixture.Options.ReaderConnectionString, fixture.ConnectionString, query, CancellationToken.None);

    private async Task WriteLensAsync(NpgsqlConnection reader, Guid? useCase, Guid group)
    {
        var pid = await ReaderLens.BackendPidAsync(reader, CancellationToken.None);
        await ReaderLens.WriteAsync(fixture.ConnectionString, pid, useCase, [group], CancellationToken.None);
    }

    private async Task<NpgsqlConnection> OpenReaderAsync()
    {
        var connection = new NpgsqlConnection(fixture.Options.ReaderConnectionString);
        await connection.OpenAsync();
        return connection;
    }
}
