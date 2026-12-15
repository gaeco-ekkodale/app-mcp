// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;

using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.Logging.Abstractions;

using OntologyRelation = Gaeco.Mcp.Domain.Models.OntologyRelation;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// From an ontology event to the relation rows, and what has to follow a change.
/// </summary>
public class OntologyIngestServiceTests
{
    private static readonly Guid OntologyId = Guid.Parse("30000000-0000-0000-0000-000000000003");

    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Site = "https://ibpdi.datacat.org/class/Site";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string HasAddress = "https://ibpdi.datacat.org/property/hasAddress";

    private const string IsPartOf = "https://ibpdi.datacat.org/property/isPartOf";

    private static OntologyRelationContent Relation(
        string property, IReadOnlyList<string> subjects, IReadOnlyList<string> objects) =>
        new() { PredicateUri = property, Subjects = subjects, Objects = objects };

    private static OntologyUpserted Ontology(params OntologyRelationContent[] relations) =>
        new()
        {
            OntologyId = OntologyId,
            Name = "ibpdi",
            Predicates = [new OntologyPredicateContent { Uri = HasAddress, Label = "has address" }],
            Relations = relations
        };

    [Fact]
    public void A_relation_with_one_subject_and_object_names_its_columns_after_them()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(HasAddress, [Building], [Address])));

        var relation = relations.ShouldHaveSingleItem();
        relation.OntologyId.ShouldBe(OntologyId);
        relation.PropertyUri.ShouldBe(HasAddress);
        relation.DomainUri.ShouldBe(Building);
        relation.RangeUri.ShouldBe(Address);
        relation.Label.ShouldBe("has address");
        relation.SubjectColumn.ShouldBe("building_id");
        relation.ObjectColumn.ShouldBe("address_id");
    }

    [Fact]
    public void A_relation_from_a_class_to_itself_gets_generic_columns()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(IsPartOf, [Building], [Building])));

        var relation = relations.ShouldHaveSingleItem();
        relation.SubjectColumn.ShouldBe("subject_id");
        relation.ObjectColumn.ShouldBe("object_id");
    }

    /// <summary>
    /// Every pair of subject and object is a row; with several of either the end has no one name.
    /// </summary>
    [Fact]
    public void Several_subjects_give_one_row_per_pair_and_generic_columns()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(HasAddress, [Building, Site], [Address])));

        relations.Select(r => (r.DomainUri, r.RangeUri)).ShouldBe([(Building, Address), (Site, Address)]);
        relations.ShouldAllBe(r => r.SubjectColumn == "subject_id" && r.ObjectColumn == "address_id");
    }

    /// <summary>
    /// Entries of one property are merged: a pair listed twice is one row, and the columns follow
    /// the subjects and objects of all entries together.
    /// </summary>
    [Fact]
    public void Entries_of_one_property_are_merged_and_deduplicated()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(HasAddress, [Building], [Address]),
            Relation(HasAddress, [Building, Site], [Address, Address])));

        relations.Select(r => (r.DomainUri, r.RangeUri)).ShouldBe([(Building, Address), (Site, Address)]);
        relations.ShouldAllBe(r => r.SubjectColumn == "subject_id" && r.ObjectColumn == "address_id");
    }

    [Fact]
    public void A_property_without_predicate_entry_has_no_label()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(IsPartOf, [Building], [Site])));

        relations.ShouldHaveSingleItem().Label.ShouldBeNull();
    }

    [Fact]
    public void A_relation_without_subjects_objects_or_property_has_no_rows()
    {
        var relations = OntologyIngestService.Project(OntologyId, Ontology(
            Relation(IsPartOf, [], [Site]),
            Relation(IsPartOf, [Building], []),
            Relation("", [Building], [Site]),
            Relation(HasAddress, [Building], [Address])));

        relations.ShouldHaveSingleItem().PropertyUri.ShouldBe(HasAddress);
    }

    [Fact]
    public void An_ontology_without_relations_has_no_relations()
    {
        OntologyIngestService.Project(OntologyId, new OntologyUpserted { OntologyId = OntologyId })
            .ShouldBeEmpty();
    }

    [Fact]
    public async Task An_upsert_replaces_the_rows_and_brings_views_and_edge_types_up_to_date()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var views = Substitute.For<IViewRefresh>();
        var graph = Substitute.For<IGraphStore>();

        catalog.ReplaceRelationsAsync(default, default!, Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new CatalogueSummary(3, 2, ["hasAddress", "hasPart"], []));

        var ingest = new OntologyIngestService(catalog, Substitute.For<IOntologyQueries>(), views, graph, NullLogger<OntologyIngestService>.Instance);

        await ingest.UpsertAsync(
            OntologyId,
            Ontology(Relation(HasAddress, [Building], [Address])),
            TestContext.Current.CancellationToken);

        await catalog.Received(1).ReplaceRelationsAsync(
            OntologyId,
            Arg.Is<IReadOnlyList<OntologyRelation>>(r => r.Count == 1 && r[0].PropertyUri == HasAddress),
            Arg.Any<CancellationToken>());
        views.Received(1).MarkStale();
        await graph.Received(1).EnsureSchemaAsync(
            Arg.Is<IReadOnlyCollection<string>>(t => t.SequenceEqual(new[] { "hasAddress", "hasPart" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Edges_of_a_property_new_to_the_catalogue_are_added_to_the_graph_store()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var graph = Substitute.For<IGraphStore>();
        var edge = new GraphEdge(Guid.NewGuid(), "hasAddress", Guid.NewGuid());

        catalog.ReplaceRelationsAsync(default, default!, Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new CatalogueSummary(1, 1, ["hasAddress"], [HasAddress]));
        catalog.TypedEdgesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new[] { edge }.ToAsyncEnumerable());

        var ingest = new OntologyIngestService(
            catalog, Substitute.For<IOntologyQueries>(), Substitute.For<IViewRefresh>(), graph,
            NullLogger<OntologyIngestService>.Instance);

        await ingest.UpsertAsync(
            OntologyId,
            Ontology(Relation(HasAddress, [Building], [Address])),
            TestContext.Current.CancellationToken);

        catalog.Received(1).TypedEdgesAsync(
            Arg.Is<IReadOnlyCollection<string>>(p => p.SequenceEqual(new[] { HasAddress })), Arg.Any<CancellationToken>());
        await graph.Received(1).UpsertEdgesAsync(
            Arg.Is<IReadOnlyCollection<GraphEdge>>(e => e.SequenceEqual(new[] { edge })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_removal_empties_the_ontology_and_regenerates_the_views()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var views = Substitute.For<IViewRefresh>();
        var graph = Substitute.For<IGraphStore>();

        catalog.ReplaceRelationsAsync(default, default!, Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new CatalogueSummary(0, 0, [], []));

        var ingest = new OntologyIngestService(catalog, Substitute.For<IOntologyQueries>(), views, graph, NullLogger<OntologyIngestService>.Instance);

        await ingest.RemoveAsync(OntologyId, TestContext.Current.CancellationToken);

        await catalog.Received(1).ReplaceRelationsAsync(
            OntologyId, Arg.Is<IReadOnlyList<OntologyRelation>>(r => r.Count == 0), Arg.Any<CancellationToken>());
        views.Received(1).MarkStale();
    }
}
