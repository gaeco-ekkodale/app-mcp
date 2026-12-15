// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The guideline projection: one classification per event, merged across guidelines into the
/// catalogue the views and describe_schema are built from, and resolved against the rights.
/// </summary>
[Collection("postgres")]
public class GuidelineCatalogTests(PostgresFixture fixture)
{
    private static readonly Guid First = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("20000000-0000-0000-0000-000000000002");

    private static readonly Guid UseCase = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid OtherUseCase = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000021");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string OtherBuildingClass = "https://example.org/other/Building";
    private const string NodeClass = "https://example.org/class/Node";
    private const string SiteClass = "https://ibpdi.datacat.org/class/Site";

    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";
    private const string YearProperty = "https://ibpdi.datacat.org/property/YearOfConstruction";
    private const string HeightProperty = "https://ibpdi.datacat.org/property/Height";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task ClearAsync() =>
        await fixture.ExecuteAsync("""
            DELETE FROM visible_property;
            DELETE FROM gaeco_access_classification_rights;
            DELETE FROM guideline_entry;
            DELETE FROM guideline_classification;
            DELETE FROM classification_property;
            DELETE FROM classification;
            """);

    /// <summary>Writes rights into the access projection the way Gaeco.Access.Projection keeps them.</summary>
    private async Task GrantAsync(
        Guid group, Guid useCase, string classification, params (string Property, string Right)[] rights)
    {
        // One jsonb object per classification: property identifier to right.
        var properties = "{" + string.Join(", ", rights.Select(r => $"\"{r.Property}\": \"{r.Right}\"")) + "}";

        await fixture.ExecuteAsync($"""
            INSERT INTO gaeco_access_classification_rights
              (use_case_id, user_group_id, classification_identifier, content_hash, properties, updated_at)
            VALUES ('{useCase}', '{group}', '{classification}', 'test', '{properties}', now());
            """);
    }

    private CatalogRepository Repository(McpDbContext context) =>
        new(context, NullLogger<CatalogRepository>.Instance);

    private static GuidelineClassification Classification(Guid guideline, string identifier, string name) =>
        new() { GuidelineId = guideline, ClassificationIdentifier = identifier, DisplayName = name };

    private static GuidelineEntry Entry(
        Guid guideline, string classification, string cpId, string property, string name, int ordinal = 0) =>
        new()
        {
            GuidelineId = guideline,
            ClassificationIdentifier = classification,
            ClassificationPropertyId = cpId,
            PropertyIdentifier = property,
            Ordinal = ordinal,
            DisplayName = name,
            DataType = "numeric"
        };

    private async Task ReplaceAsync(Guid guideline, string identifier, params GuidelineEntry[] entries)
    {
        await using var context = fixture.CreateContext();
        await Repository(context).ReplaceGuidelineClassificationAsync(
            Classification(guideline, identifier, identifier[(identifier.LastIndexOf('/') + 1)..]),
            entries, Cancel);
    }

    private async Task<List<string>> ColumnsOfAsync(string identifier)
    {
        await using var context = fixture.CreateContext();

        return await context.ClassificationProperties
            .AsNoTracking()
            .Where(p => p.ClassificationIdentifier == identifier)
            .OrderBy(p => p.ColumnName)
            .Select(p => p.ColumnName)
            .ToListAsync(Cancel);
    }

    private async Task<SortedDictionary<string, string>> ViewNamesAsync()
    {
        await using var context = fixture.CreateContext();

        var names = await context.Classifications
            .AsNoTracking()
            .ToDictionaryAsync(c => c.Identifier, c => c.ViewName, Cancel);

        return new SortedDictionary<string, string>(names, StringComparer.Ordinal);
    }

    /// <summary>
    /// The event is the complete classification: a classification property it does not list is
    /// removed from the entries and the catalogue.
    /// </summary>
    [Fact]
    public async Task An_upsert_replaces_what_the_guideline_said_about_the_classification()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ReplaceAsync(First, BuildingClass,
            Entry(First, BuildingClass, "cp-area", AreaProperty, "Gross Floor Area", 0),
            Entry(First, BuildingClass, "cp-year", YearProperty, "Year Of Construction", 1));

        (await ColumnsOfAsync(BuildingClass)).ShouldBe(["gross_floor_area", "year_of_construction"]);

        await ReplaceAsync(First, BuildingClass,
            Entry(First, BuildingClass, "cp-year", YearProperty, "Year Of Construction", 0));

        (await ColumnsOfAsync(BuildingClass)).ShouldBe(["year_of_construction"]);

        await using var context = fixture.CreateContext();
        var entries = await context.GuidelineEntries.AsNoTracking().ToListAsync(Cancel);
        entries.ShouldHaveSingleItem().ClassificationPropertyId.ShouldBe("cp-year");
    }

    /// <summary>
    /// At-least-once delivery: the same event twice leaves the same catalogue, names included.
    /// </summary>
    [Fact]
    public async Task Applying_an_upsert_twice_changes_nothing()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        var entry = Entry(First, BuildingClass, "cp-area", AreaProperty, "Gross Floor Area");

        await ReplaceAsync(First, BuildingClass, entry);
        var names = await ViewNamesAsync();
        var columns = await ColumnsOfAsync(BuildingClass);

        await ReplaceAsync(First, BuildingClass, entry);

        (await ViewNamesAsync()).ShouldBe(names);
        (await ColumnsOfAsync(BuildingClass)).ShouldBe(columns);
    }

    /// <summary>
    /// A classification without properties is still a classification, and still a view.
    /// </summary>
    [Fact]
    public async Task A_classification_without_properties_is_kept()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ReplaceAsync(First, SiteClass);

        (await ViewNamesAsync()).ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, string>(SiteClass, "v_site"));
        (await ColumnsOfAsync(SiteClass)).ShouldBeEmpty();
    }

    /// <summary>
    /// Two guidelines may define the same classification. The catalogue entry is the union of what
    /// they say, and it lasts exactly as long as one of them still defines it.
    /// </summary>
    [Fact]
    public async Task A_classification_is_deleted_only_when_no_guideline_defines_it()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ReplaceAsync(First, BuildingClass,
            Entry(First, BuildingClass, "cp-area", AreaProperty, "Gross Floor Area"));
        await ReplaceAsync(Second, BuildingClass,
            Entry(Second, BuildingClass, "cp-height", HeightProperty, "Height"));

        (await ColumnsOfAsync(BuildingClass)).ShouldBe(["gross_floor_area", "height"]);

        await using (var context = fixture.CreateContext())
        {
            var changed = await Repository(context).DeleteGuidelineClassificationAsync(First, BuildingClass, Cancel);
            changed.ShouldBe([BuildingClass]);
        }

        (await ViewNamesAsync()).Keys.ShouldContain(BuildingClass);
        (await ColumnsOfAsync(BuildingClass)).ShouldBe(["height"], "what the first guideline said is gone");

        await using (var context = fixture.CreateContext())
        {
            var changed = await Repository(context).DeleteGuidelineAsync(Second, Cancel);
            changed.ShouldBe([BuildingClass]);

            (await Repository(context).DeleteGuidelineAsync(Second, Cancel))
                .ShouldBeEmpty("a deletion delivered twice finds nothing the second time");
        }

        (await ViewNamesAsync()).ShouldBeEmpty();
        (await ColumnsOfAsync(BuildingClass)).ShouldBeEmpty();
    }

    /// <summary>
    /// The names depend on which classifications exist, not on the order the events brought them
    /// in - a replay ends with the names the original run had, and the index views stay reserved.
    /// </summary>
    [Fact]
    public async Task View_names_do_not_depend_on_the_arrival_order()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");

        await ClearAsync();
        await ReplaceAsync(First, OtherBuildingClass);
        await ReplaceAsync(First, NodeClass);
        await ReplaceAsync(Second, BuildingClass);
        var oneOrder = await ViewNamesAsync();

        await ClearAsync();
        await ReplaceAsync(Second, BuildingClass);
        await ReplaceAsync(First, NodeClass);
        await ReplaceAsync(First, OtherBuildingClass);
        var otherOrder = await ViewNamesAsync();

        otherOrder.ShouldBe(oneOrder);

        // Ordered by identifier: "https://example.org/..." sorts ahead of "https://ibpdi...".
        oneOrder[OtherBuildingClass].ShouldBe("v_building");
        oneOrder[BuildingClass].ShouldBe("v_building_2");
        oneOrder[NodeClass].ShouldBe("v_node_2", "v_node is the node index");

        // And the name comes back once the classification that took it is gone.
        await using (var context = fixture.CreateContext())
            await Repository(context).DeleteGuidelineClassificationAsync(First, OtherBuildingClass, Cancel);

        (await ViewNamesAsync())[BuildingClass].ShouldBe("v_building");
    }

    /// <summary>
    /// A right names a use case and a classification, never a guideline - it is resolved against
    /// whichever guideline defines the classification, by the property identifier. Read and Write
    /// are stored as their PropertyRight numbers.
    /// </summary>
    [Fact]
    public async Task Rights_resolve_through_the_guidelines_without_a_use_case_on_them()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ReplaceAsync(First, BuildingClass,
            Entry(First, BuildingClass, "cp-area", AreaProperty, "Gross Floor Area", 0),
            Entry(First, BuildingClass, "cp-year", YearProperty, "Year Of Construction", 1),
            Entry(First, BuildingClass, "cp-height", HeightProperty, "Height", 2));

        // Read and Write by the property identifier; the classification property id of the height
        // matches nothing, and neither does a right this service does not know.
        await GrantAsync(Planners, UseCase, BuildingClass,
            (AreaProperty, "Read"), (YearProperty, "Write"), ("cp-height", "Read"), (HeightProperty, "Admin"));

        await using var context = fixture.CreateContext();
        var repository = Repository(context);

        (await repository.GetUseCasesNamingAsync([BuildingClass], Cancel)).ShouldBe([UseCase]);
        (await repository.GetUseCasesNamingAsync([SiteClass], Cancel)).ShouldBeEmpty();

        await repository.RebuildVisiblePropertiesAsync(UseCase, [BuildingClass], Cancel);

        var visible = await context.VisibleProperties
            .AsNoTracking()
            .OrderBy(v => v.PropertyIdentifier)
            .ToListAsync(Cancel);

        visible.Select(v => (v.UseCaseId, v.PropertyIdentifier, v.AccessRight)).ShouldBe(
        [
            (UseCase, AreaProperty, PropertyRight.Read),
            (UseCase, YearProperty, PropertyRight.Write)
        ]);

        // Once the guideline withdraws the classification, the same rights resolve to nothing.
        await repository.DeleteGuidelineAsync(First, Cancel);
        await repository.RebuildVisiblePropertiesAsync(UseCase, [BuildingClass], Cancel);

        (await context.VisibleProperties.AsNoTracking().CountAsync(Cancel)).ShouldBe(0);
    }

    /// <summary>
    /// A guideline event rebuilds only the classifications it touched, and leaves the resolved
    /// rights of the others - and of other use cases - as they were.
    /// </summary>
    [Fact]
    public async Task A_rebuild_for_some_classifications_leaves_the_others_alone()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await fixture.ExecuteAsync($"""
            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Planners}', '{UseCase}',      '{SiteClass}',     'p-site',   2),
              ('{Planners}', '{OtherUseCase}', '{BuildingClass}', 'p-other',  2),
              ('{Planners}', '{UseCase}',      '{BuildingClass}', 'p-stale',  2);
            """);

        await using var context = fixture.CreateContext();
        await Repository(context).RebuildVisiblePropertiesAsync(UseCase, [BuildingClass], Cancel);

        var left = await context.VisibleProperties
            .AsNoTracking()
            .OrderBy(v => v.PropertyIdentifier)
            .Select(v => v.PropertyIdentifier)
            .ToListAsync(Cancel);

        left.ShouldBe(["p-other", "p-site"], "only the building rows of this use case were rebuilt");
    }

    /// <summary>
    /// The views of the last guideline go with it, although an empty catalogue generates nothing.
    /// </summary>
    [Fact]
    public async Task The_views_of_the_last_guideline_go_with_it()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        await fixture.ExecuteAsync("DELETE FROM ontology_relation;");

        await ReplaceAsync(First, SiteClass,
            Entry(First, SiteClass, "cp-height", HeightProperty, "Height"));

        await using var context = fixture.CreateContext();
        var generator = new ViewGenerator(context, NullLogger<ViewGenerator>.Instance);

        await generator.RegenerateAsync(Cancel);
        (await GeneratedViewsAsync()).ShouldContain("v_site");

        await Repository(context).DeleteGuidelineAsync(First, Cancel);
        await generator.RegenerateAsync(Cancel);

        (await GeneratedViewsAsync()).ShouldNotContain("v_site");
    }

    private async Task<List<string>> GeneratedViewsAsync()
    {
        await using var context = fixture.CreateContext();

        return await context.Database
            .SqlQueryRaw<string>(
                "SELECT table_name AS \"Value\" FROM information_schema.views WHERE table_schema = 'public'")
            .ToListAsync(Cancel);
    }

    /// <summary>
    /// The reader role sees the merged catalogue, never the per guideline rows behind it.
    /// </summary>
    [Fact]
    public async Task The_reader_cannot_read_the_guideline_rows()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");

        await using var connection = new NpgsqlConnection(fixture.Options.ReaderConnectionString);
        await connection.OpenAsync(Cancel);

        foreach (var table in new[] { "guideline_entry", "guideline_classification" })
        {
            await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
            var denied = await Should.ThrowAsync<PostgresException>(() => command.ExecuteScalarAsync(Cancel));
            denied.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        }
    }
}
