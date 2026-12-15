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
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The relation catalogue: each ontology replaces its own rows, and names are minted across all.
/// </summary>
[Collection("postgres")]
public class OntologyCatalogTests(PostgresFixture fixture)
{
    private static readonly Guid Ibpdi = Guid.Parse("30000000-0000-0000-0000-000000000003");
    private static readonly Guid Other = Guid.Parse("40000000-0000-0000-0000-000000000004");

    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Site = "https://ibpdi.datacat.org/class/Site";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string HasAddress = "https://ibpdi.datacat.org/property/hasAddress";
    private const string OtherHasAddress = "https://example.org/other/hasAddress";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static OntologyRelation Relation(string property, string domain, string range, string? label = null) =>
        new()
        {
            PropertyUri = property,
            DomainUri = domain,
            RangeUri = range,
            Label = label,
            SubjectColumn = "subject_id",
            ObjectColumn = "address_id"
        };

    private async Task<CatalogueSummary> ReplaceAsync(Guid ontology, params OntologyRelation[] relations)
    {
        await using var context = fixture.CreateContext();
        return await new CatalogRepository(context, NullLogger<CatalogRepository>.Instance)
            .ReplaceRelationsAsync(ontology, relations, Cancel);
    }

    private async Task<List<OntologyRelation>> RowsAsync()
    {
        await using var context = fixture.CreateContext();
        return await context.OntologyRelations.AsNoTracking()
            .OrderBy(r => r.OntologyId).ThenBy(r => r.PropertyUri).ThenBy(r => r.DomainUri)
            .ToListAsync(Cancel);
    }

    [Fact]
    public async Task An_ontology_replaces_its_own_rows_and_leaves_the_others()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await fixture.ExecuteAsync("DELETE FROM ontology_relation;");

        await ReplaceAsync(Other, Relation(OtherHasAddress, Building, Address));
        await ReplaceAsync(Ibpdi, Relation(HasAddress, Building, Address), Relation(HasAddress, Site, Address));
        var summary = await ReplaceAsync(Ibpdi, Relation(HasAddress, Site, Address, "has address"));

        var rows = await RowsAsync();
        rows.Select(r => (r.OntologyId, r.PropertyUri, r.DomainUri)).ShouldBe(
        [
            (Ibpdi, HasAddress, Site),
            (Other, OtherHasAddress, Building)
        ]);
        rows[0].Label.ShouldBe("has address");

        // Two properties with the same local name get one view each.
        rows.Select(r => r.ViewName).Distinct().Count().ShouldBe(2);
        summary.RelationCount.ShouldBe(2);
        summary.OntologyCount.ShouldBe(2);
    }

    [Fact]
    public async Task No_relations_remove_the_ontology()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await fixture.ExecuteAsync("DELETE FROM ontology_relation;");

        await ReplaceAsync(Other, Relation(OtherHasAddress, Building, Address));
        await ReplaceAsync(Ibpdi, Relation(HasAddress, Building, Address));

        var summary = await ReplaceAsync(Ibpdi);

        (await RowsAsync()).ShouldHaveSingleItem().OntologyId.ShouldBe(Other);
        summary.OntologyCount.ShouldBe(1);
    }

    /// <summary>
    /// Edges that arrived before their property had an edge type are found under the type it gets.
    /// </summary>
    [Fact]
    public async Task A_property_new_to_the_catalogue_brings_its_earlier_edges()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await fixture.ExecuteAsync("DELETE FROM ontology_relation; DELETE FROM edge;");

        var subject = Guid.NewGuid();
        var @object = Guid.NewGuid();
        await fixture.ExecuteAsync($"""
            INSERT INTO node (id, classification_identifier, name, updated_at) VALUES
              ('{subject}', '{Building}', NULL, now()), ('{@object}', '{Address}', NULL, now());
            INSERT INTO edge (subject_id, property_uri, object_id, subject_classification, object_classification)
            VALUES ('{subject}', '{HasAddress}', '{@object}', '{Building}', '{Address}');
            """);

        var first = await ReplaceAsync(Ibpdi, Relation(HasAddress, Building, Address));
        var again = await ReplaceAsync(Ibpdi, Relation(HasAddress, Building, Address));

        first.AddedProperties.ShouldBe([HasAddress]);
        again.AddedProperties.ShouldBeEmpty();

        await using var context = fixture.CreateContext();
        var edges = await new CatalogRepository(context, NullLogger<CatalogRepository>.Instance)
            .TypedEdgesAsync([HasAddress], Cancel)
            .ToListAsync(Cancel);

        var edgeType = (await RowsAsync()).Single().EdgeType;
        edges.ShouldBe([new GraphEdge(subject, edgeType, @object)]);
    }
}
