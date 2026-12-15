// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Data.Common;

using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The generated views against a real database: the forgiving casts and the node index.
/// </summary>
/// <remarks>
/// The values behind the views were typed by people and imported from files. The guideline in
/// front of this service declares latitude an integer while the data is decimal, and booleans
/// arrive as empty strings - so the property worth a real database here is that one bad value
/// costs one cell, never the view.
/// </remarks>
[Collection("postgres")]
public class GeneratedViewTests(PostgresFixture fixture)
{
    private static readonly Guid UseCase = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Readers = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000009");

    private static readonly Guid GoodBuilding = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid BadBuilding = Guid.Parse("cccccccc-0000-0000-0000-000000000002");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";
    private const string HeatedProperty = "https://ibpdi.datacat.org/property/Heated";

    /// <summary>
    /// Two buildings; one carries values that do not parse as their declared types.
    /// </summary>
    private async Task SeedAndRegenerateAsync()
    {
        await fixture.ExecuteAsync($"""
            DELETE FROM visible_property;
            DELETE FROM node;
            DELETE FROM classification_property;
            DELETE FROM classification;
            DELETE FROM ontology_relation;

            INSERT INTO classification (identifier, display_name, description, view_name)
            VALUES ('{BuildingClass}', 'Building', NULL, 'v_building');

            INSERT INTO classification_property
              (classification_identifier, property_identifier, display_name, column_name,
               data_type, enum_values, description)
            VALUES
              ('{BuildingClass}', '{AreaProperty}', 'Gross Floor Area', 'gross_floor_area',
               'numeric', NULL, NULL),
              ('{BuildingClass}', '{HeatedProperty}', 'Heated', 'heated',
               'boolean', NULL, NULL);

            INSERT INTO node (id, classification_identifier, name, updated_at) VALUES
              ('{GoodBuilding}', '{BuildingClass}', 'Hauptgebäude Ost', now()),
              ('{BadBuilding}',  '{BuildingClass}', 'Nebengebäude',     now());

            DELETE FROM edge;
            INSERT INTO edge (subject_id, property_uri, object_id, subject_classification, object_classification)
            VALUES ('{GoodBuilding}', 'https://example.org/p/contains', '{BadBuilding}', '{BuildingClass}', '{BuildingClass}');

            INSERT INTO node_property (node_id, classification_identifier, property_identifier, value) VALUES
              ('{GoodBuilding}', '{BuildingClass}', '{AreaProperty}',   '4200.5'),
              ('{GoodBuilding}', '{BuildingClass}', '{HeatedProperty}', 'true'),
              ('{BadBuilding}',  '{BuildingClass}', '{AreaProperty}',   'ca. viertausend'),
              ('{BadBuilding}',  '{BuildingClass}', '{HeatedProperty}', '');

            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Readers}', '{UseCase}', '{BuildingClass}', '{AreaProperty}', 2),
              ('{Readers}', '{UseCase}', '{BuildingClass}', '{HeatedProperty}', 2);
            """);

        await using var context = fixture.CreateContext();
        await new ViewGenerator(context, NullLogger<ViewGenerator>.Instance).RegenerateAsync();
    }

    /// <summary>
    /// The failure this whole arrangement exists to prevent: before the forgiving casts, the one
    /// unparseable value made every SELECT against the view fail, including for rows that were fine.
    /// </summary>
    [Fact]
    public async Task A_value_that_does_not_parse_costs_its_cell_and_nothing_else()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            "SELECT name, gross_floor_area, heated FROM v_building ORDER BY name");

        rows.Count.ShouldBe(2);

        var (good, bad) = (rows[0], rows[1]);

        good[0].ShouldBe("Hauptgebäude Ost");
        Convert.ToDecimal(good[1]).ShouldBe(4200.5m);
        good[2].ShouldBe(true);

        bad[0].ShouldBe("Nebengebäude");
        bad[1].ShouldBeNull("'ca. viertausend' is not a number, and only this cell pays for that");
        bad[2].ShouldBeNull("an empty string is not a boolean");
    }

    /// <summary>
    /// A column the caller may not read is NULL in the generated view: it neither shows, nor counts,
    /// nor matches a filter.
    /// </summary>
    [Fact]
    public async Task A_column_without_a_right_is_null_and_matches_nothing()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var heatedOnly = Guid.NewGuid();
        await fixture.ExecuteAsync($"""
            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES ('{heatedOnly}', '{UseCase}', '{BuildingClass}', '{HeatedProperty}', 2);
            """);

        var rows = await ReadAsync(
            "SELECT count(*), count(gross_floor_area), count(heated) FROM v_building", group: heatedOnly);

        Convert.ToInt64(rows[0][0]).ShouldBe(2);
        Convert.ToInt64(rows[0][1]).ShouldBe(0);
        Convert.ToInt64(rows[0][2]).ShouldBe(1);

        var filtered = await ReadAsync(
            "SELECT count(*) FROM v_building WHERE gross_floor_area > 0", group: heatedOnly);

        Convert.ToInt64(filtered[0][0]).ShouldBe(0);

        var allowed = await ReadAsync("SELECT count(*) FROM v_building WHERE gross_floor_area > 0");
        Convert.ToInt64(allowed[0][0]).ShouldBe(1);
    }

    /// <summary>
    /// The entry point for "where does this name live?", and it obeys the same policies.
    /// </summary>
    [Fact]
    public async Task The_node_index_lists_visible_nodes_and_where_to_query_them()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            "SELECT name, view_name FROM v_node WHERE name ILIKE '%hauptgebäude%'");

        rows.ShouldHaveSingleItem();
        rows[0][0].ShouldBe("Hauptgebäude Ost");
        rows[0][1].ShouldBe("v_building");
    }

    /// <summary>
    /// The index is a view over the node table, so the node policy decides what it lists.
    /// </summary>
    [Fact]
    public async Task The_node_index_shows_nothing_to_a_caller_without_rights()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            "SELECT name FROM v_node", group: Guid.NewGuid());

        rows.ShouldBeEmpty();
    }

    /// <summary>
    /// "Tell me about this node" without the wide view: only the properties it actually has,
    /// under the same column names the wide view uses.
    /// </summary>
    [Fact]
    public async Task The_property_index_lists_the_filled_properties_of_one_node()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            $"SELECT column_name, value FROM v_property WHERE node_id = '{GoodBuilding}' " +
            "ORDER BY column_name");

        rows.Count.ShouldBe(2);
        rows[0][0].ShouldBe("gross_floor_area");
        rows[0][1].ShouldBe("4200.5");
        rows[1][0].ShouldBe("heated");
    }

    /// <summary>
    /// Underneath the property index sits node_property and its policy, so it obeys the rights
    /// per property, not just per node.
    /// </summary>
    [Fact]
    public async Task The_property_index_shows_nothing_to_a_caller_without_rights()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            "SELECT column_name FROM v_property", group: Guid.NewGuid());

        rows.ShouldBeEmpty();
    }

    /// <summary>
    /// The containment walk: everything above a node, nearest first, under the caller's rights.
    /// </summary>
    [Fact]
    public async Task Ancestors_walks_up_the_edges_and_obeys_the_rights()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            $"SELECT name, depth FROM mcp_ancestors('{BadBuilding}')");

        rows.ShouldHaveSingleItem();
        rows[0][0].ShouldBe("Hauptgebäude Ost");
        Convert.ToInt32(rows[0][1]).ShouldBe(1);

        var unseen = await ReadAsync(
            $"SELECT name FROM mcp_ancestors('{BadBuilding}')", group: Guid.NewGuid());

        unseen.ShouldBeEmpty("the edge and node policies apply inside the walk");
    }

    /// <summary>
    /// The IFC catalogue as one script ran out of memory. Across several blocks of classifications
    /// each view is a command of its own, and every view comes out with its columns and its grant.
    /// </summary>
    [Fact]
    public async Task Many_classifications_are_generated_one_view_per_command()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        const int classes = 250;

        await fixture.ExecuteAsync($"""
            DELETE FROM visible_property;
            DELETE FROM node;
            DELETE FROM classification_property;
            DELETE FROM classification;
            DELETE FROM ontology_relation;

            INSERT INTO classification (identifier, display_name, description, view_name)
            SELECT 'https://example.org/class/C' || i, 'C' || i, NULL, 'v_c' || i
              FROM generate_series(1, {classes}) i;

            INSERT INTO classification_property
              (classification_identifier, property_identifier, display_name, column_name,
               data_type, enum_values, description)
            SELECT 'https://example.org/class/C' || i, 'https://example.org/property/P' || j,
                   'P' || j, 'p' || j, (ARRAY['text', 'numeric', 'boolean'])[j], NULL, NULL
              FROM generate_series(1, {classes}) i, generate_series(1, 3) j;

            INSERT INTO ontology_relation
              (ontology_id, property_uri, domain_uri, range_uri, label, view_name, edge_type,
               subject_column, object_column)
            VALUES
              ('{UseCase}', 'https://example.org/p/contains', 'https://example.org/class/C1',
               'https://example.org/class/C2', NULL, 'r_contains', 'contains', 'container_id', 'part_id'),
              ('{UseCase}', 'https://example.org/p/contains', 'https://example.org/class/C3',
               'https://example.org/class/C2', NULL, 'r_contains', 'contains', 'container_id', 'part_id');

            DROP VIEW IF EXISTS v_gone;
            CREATE VIEW v_gone AS SELECT 1 AS one;
            """);

        var commands = new CommandRecorder();
        var options = new DbContextOptionsBuilder<McpDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .AddInterceptors(commands)
            .Options;

        await using (var context = new McpDbContext(options))
            await new ViewGenerator(context, NullLogger<ViewGenerator>.Instance)
                .RegenerateAsync(TestContext.Current.CancellationToken);

        var expected = Enumerable.Range(1, classes).Select(i => "v_c" + i)
            .Append("v_node").Append("v_property").Append("r_contains")
            .Order(StringComparer.Ordinal)
            .ToList();

        var creating = commands.Texts.Where(t => t.Contains("CREATE VIEW", StringComparison.Ordinal)).ToList();
        creating.Count.ShouldBe(expected.Count, "one command per view");
        creating.ShouldAllBe(t => t.Split("CREATE VIEW", StringSplitOptions.None).Length == 2);

        var views = await ReadOwnerAsync(
            """
            SELECT v.table_name,
                   (SELECT count(*) FROM information_schema.columns c
                     WHERE c.table_schema = 'public' AND c.table_name = v.table_name),
                   has_table_privilege('mcp_reader', 'public.' || v.table_name, 'SELECT')
              FROM information_schema.views v
             WHERE v.table_schema = 'public'
               AND (v.table_name LIKE 'v\_%' OR v.table_name LIKE 'r\_%')
            """);

        views.Select(v => (string)v[0]!).Order(StringComparer.Ordinal).ToList()
            .ShouldBe(expected, "v_gone is no longer in the catalogue");
        views.ShouldAllBe(v => (bool)v[2]!, "every view is granted to the reader");
        views.Where(v => ((string)v[0]!).StartsWith("v_c", StringComparison.Ordinal))
            .ShouldAllBe(v => Convert.ToInt32(v[1]) == 5, "id, name and the three properties");
    }

    private async Task<List<object?[]>> ReadOwnerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = new List<object?[]>();

        while (await reader.ReadAsync())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(values);
        }

        return rows;
    }

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public List<string> Texts { get; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Texts.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>
    /// The one formula a model reliably writes wrong, checked against a known distance.
    /// </summary>
    [Fact]
    public async Task Distance_between_frankfurt_and_berlin_is_about_424_km()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAndRegenerateAsync();

        var rows = await ReadAsync(
            "SELECT mcp_distance_km(50.1109, 8.6821, 52.5200, 13.4050)");

        Convert.ToDouble(rows[0][0]).ShouldBeInRange(420, 430);
    }

    private async Task<List<object?[]>> ReadAsync(string sql, Guid? group = null)
    {
        await using var connection = new NpgsqlConnection(fixture.Options.ReaderConnectionString);
        await connection.OpenAsync();

        var pid = await ReaderLens.BackendPidAsync(connection, CancellationToken.None);
        await ReaderLens.WriteAsync(
            fixture.ConnectionString, pid, UseCase, [group ?? Readers], CancellationToken.None);

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = new List<object?[]>();

        while (await reader.ReadAsync())
        {
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);

            rows.Add(values);
        }

        return rows;
    }
}
