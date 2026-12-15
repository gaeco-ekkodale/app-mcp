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
using Gaeco.Ontology.Projection.Entities;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Domain.Schema;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;

using OntologyRelation = Gaeco.Mcp.Domain.Models.OntologyRelation;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// Turns the ontology projection (Gaeco.Ontology.Projection) into the relations a caller is allowed
/// to traverse.
/// </summary>
/// <remarks>
/// Runs in the projection's batch transaction, so the catalogue commits with the projection and its
/// read position.
/// </remarks>
public class OntologyIngestService(
    ICatalogRepository catalog,
    IOntologyQueries ontologies,
    IViewRefresh viewRefresh,
    IGraphStore graphStore,
    ILogger<OntologyIngestService> logger) : IOntologyProjectionHandler
{
    private const int BackfillChunk = 1000;

    /// <inheritdoc />
    public async Task OnBatchAppliedAsync(OntologyChanges changes, CancellationToken cancellationToken)
    {
        foreach (var deleted in changes.DeletedOntologies)
            await RemoveAsync(deleted.OntologyId, cancellationToken);

        foreach (var upserted in changes.UpsertedOntologies)
            await UpsertAsync(upserted.OntologyId, await ReadAsync(upserted.OntologyId, cancellationToken), cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The batches mark the views stale before they commit; a regeneration that ran in between read
    /// the catalogue without them. This runs after the last batch is saved.
    /// </remarks>
    public Task OnCaughtUpAsync(string topic, CancellationToken cancellationToken)
    {
        viewRefresh.MarkStale();
        return Task.CompletedTask;
    }

    /// <summary>Replaces the relations of one ontology with those of the event.</summary>
    /// <param name="ontologyId">The ontology.</param>
    /// <param name="upserted">The complete ontology.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task UpsertAsync(
        Guid ontologyId, OntologyUpserted upserted, CancellationToken cancellationToken = default)
    {
        var relations = Project(ontologyId, upserted);

        // Replaces this ontology's rows and returns the catalogue as it now stands, names minted
        // across all of it.
        var catalogue = await catalog.ReplaceRelationsAsync(ontologyId, relations, cancellationToken);

        viewRefresh.MarkStale();

        // The graph store has to know an edge type before the ingest can write one. Done here
        // rather than lazily at the first edge, so a missing type is a startup problem rather than
        // a silently dropped relation.
        //
        // From the whole catalogue, not this ontology: the edge types of the ontologies already
        // loaded are still traversed and their types still have to exist.
        await graphStore.EnsureSchemaAsync(catalogue.EdgeTypes, cancellationToken);

        // The state topics and the ontologies are read independently. Edges that arrived before
        // their property had an edge type are only in Postgres until now.
        var backfilled = await BackfillEdgesAsync(catalogue.AddedProperties, cancellationToken);

        logger.LogInformation(
            "Ontology {Id} applied: {Count} relations over {Properties} object properties. "
            + "The catalogue now holds {Total} relations from {Ontologies} ontologies, "
            + "{EdgeTypes} edge types; {Backfilled} earlier edges added to the graph store.",
            ontologyId, relations.Count,
            relations.Select(r => r.PropertyUri).Distinct(StringComparer.Ordinal).Count(),
            catalogue.RelationCount, catalogue.OntologyCount, catalogue.EdgeTypes.Count, backfilled);
    }

    /// <summary>One ontology from the projection, in the form of its event.</summary>
    private async Task<OntologyUpserted> ReadAsync(Guid ontologyId, CancellationToken cancellationToken)
    {
        var predicates = await ontologies.Predicates
            .Where(p => p.OntologyId == ontologyId)
            .Select(p => new OntologyPredicateContent { Uri = p.Uri, Label = p.Label })
            .ToListAsync(cancellationToken);

        var classes = await ontologies.RelationClasses
            .Where(r => r.OntologyId == ontologyId)
            .Select(r => new { r.PropertyUri, r.Role, r.ClassUri })
            .ToListAsync(cancellationToken);

        var relations = classes
            .GroupBy(r => r.PropertyUri, StringComparer.Ordinal)
            .Select(g => new OntologyRelationContent
            {
                PredicateUri = g.Key,
                Subjects = [.. g.Where(r => r.Role == OntologyRelationRole.Subject).Select(r => r.ClassUri)],
                Objects = [.. g.Where(r => r.Role == OntologyRelationRole.Object).Select(r => r.ClassUri)]
            })
            .ToList();

        return new OntologyUpserted { OntologyId = ontologyId, Predicates = predicates, Relations = relations };
    }

    private async Task<int> BackfillEdgesAsync(
        IReadOnlyList<string> propertyUris, CancellationToken cancellationToken)
    {
        if (propertyUris.Count == 0)
            return 0;

        var count = 0;
        var buffer = new List<GraphEdge>(BackfillChunk);

        await foreach (var edge in catalog.TypedEdgesAsync(propertyUris, cancellationToken))
        {
            buffer.Add(edge);

            if (buffer.Count == BackfillChunk)
            {
                await graphStore.UpsertEdgesAsync(buffer, cancellationToken);
                count += buffer.Count;
                buffer.Clear();
            }
        }

        await graphStore.UpsertEdgesAsync(buffer, cancellationToken);
        return count + buffer.Count;
    }

    /// <summary>Forgets one ontology, leaving the relations the others name in place.</summary>
    /// <param name="ontologyId">The ontology that was deleted.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task RemoveAsync(Guid ontologyId, CancellationToken cancellationToken = default)
    {
        var catalogue = await catalog.ReplaceRelationsAsync(ontologyId, [], cancellationToken);

        viewRefresh.MarkStale();

        logger.LogWarning(
            "Ontology {Id} removed; its relation views are gone and the relations it named can no "
            + "longer be traversed by name. The edges themselves are untouched, and {Total} "
            + "relations from {Ontologies} other ontologies remain.",
            ontologyId, catalogue.RelationCount, catalogue.OntologyCount);
    }

    /// <summary>
    /// The relations of an ontology: one row per property, subject and object.
    /// </summary>
    /// <remarks>
    /// The entries of one property are merged, and a pair listed twice is one row, because a row is
    /// keyed by property, subject and object.
    /// </remarks>
    /// <param name="ontologyId">The ontology the rows are filed under.</param>
    /// <param name="upserted">The event.</param>
    public static List<OntologyRelation> Project(Guid ontologyId, OntologyUpserted upserted)
    {
        var labels = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var predicate in upserted.Predicates ?? [])
            labels.TryAdd(predicate.Uri, predicate.Label);

        var relations = new List<OntologyRelation>();

        var byProperty = (upserted.Relations ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r.PredicateUri))
            .GroupBy(r => r.PredicateUri, StringComparer.Ordinal);

        foreach (var entries in byProperty)
        {
            var pairs = entries
                .SelectMany(r => Iris(r.Subjects).SelectMany(s => Iris(r.Objects).Select(o => (Subject: s, Object: o))))
                .Distinct()
                .ToList();

            if (pairs.Count == 0)
                continue;

            var subjects = pairs.Select(p => p.Subject).Distinct(StringComparer.Ordinal).ToList();
            var objects = pairs.Select(p => p.Object).Distinct(StringComparer.Ordinal).ToList();

            // The ends are named after the classifications only where there is no doubt which one
            // is meant. A property declared over forty subjects has no one subject class, and
            // naming the column after whichever came first would be a guess the model then writes
            // into its queries.
            var subjectColumn = subjects.Count == 1
                ? SqlNaming.EndpointColumn(subjects[0])
                : "subject_id";

            var objectColumn = objects.Count == 1
                ? SqlNaming.EndpointColumn(objects[0])
                : "object_id";

            // A relation from a class to itself (Meter hasSubMeter Meter) would name both columns
            // the same, which no view can hold.
            if (subjectColumn == objectColumn)
            {
                subjectColumn = "subject_id";
                objectColumn = "object_id";
            }

            var label = labels.GetValueOrDefault(entries.Key);

            // The catalogue still keeps every pair. Which relations a caller is shown is decided
            // by whether both ends are classifications they can see, and that question needs the
            // pairs - it is only the generated SQL that collapses to one view.
            //
            // The view name and the edge type are not set here. They have to be unique across
            // every ontology the platform has loaded, not just within this one, so the catalogue
            // mints them once the ontology has been merged into it.
            foreach (var (subject, @object) in pairs)
            {
                relations.Add(new OntologyRelation
                {
                    OntologyId = ontologyId,
                    PropertyUri = entries.Key,
                    DomainUri = subject,
                    RangeUri = @object,
                    Label = label,
                    SubjectColumn = subjectColumn,
                    ObjectColumn = objectColumn
                });
            }
        }

        return relations;
    }

    private static IEnumerable<string> Iris(IReadOnlyList<string>? iris) =>
        (iris ?? []).Where(iri => !string.IsNullOrWhiteSpace(iri));
}
