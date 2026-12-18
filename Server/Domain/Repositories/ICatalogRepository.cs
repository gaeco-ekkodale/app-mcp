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

namespace Gaeco.Mcp.Domain.Repositories;

/// <summary>
/// The write side of everything that describes the data rather than being it: the guidelines, the
/// ontology, and the rights resolved from the access rights.
/// </summary>
/// <remarks>
/// The guideline methods return the classifications whose catalogue entry they touched: the caller
/// marks the views stale and rebuilds the resolved rights of the use cases naming them.
/// </remarks>
public interface ICatalogRepository
{
    /// <summary>
    /// Replaces what one guideline says about one classification and updates its merged catalogue
    /// entry.
    /// </summary>
    /// <remarks>
    /// The entries are the complete state of the classification; properties not among them are
    /// removed. View and column names are minted here over the merged catalogue, so the caller
    /// leaves them out.
    /// </remarks>
    /// <param name="classification">The classification as this guideline defines it.</param>
    /// <param name="entries">All of its classification properties in this guideline.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The classifications whose catalogue entry changed.</returns>
    Task<IReadOnlyList<string>> ReplaceGuidelineClassificationAsync(
        GuidelineClassification classification,
        IReadOnlyList<GuidelineEntry> entries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes one classification from one guideline; the catalogue entry goes only when no other
    /// guideline defines it.
    /// </summary>
    /// <param name="guidelineId">The guideline.</param>
    /// <param name="classificationIdentifier">The classification to remove.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The classifications whose catalogue entry changed; empty if it was not known.</returns>
    Task<IReadOnlyList<string>> DeleteGuidelineClassificationAsync(
        Guid guidelineId,
        string classificationIdentifier,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every classification of one guideline, as <see cref="DeleteGuidelineClassificationAsync"/>
    /// does for one.
    /// </summary>
    /// <param name="guidelineId">The guideline that was deleted.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The classifications whose catalogue entry changed; empty if it was not known.</returns>
    Task<IReadOnlyList<string>> DeleteGuidelineAsync(
        Guid guidelineId, CancellationToken cancellationToken = default);

    /// <summary>The use cases whose access rights name one of the classifications.</summary>
    /// <param name="classificationIdentifiers">The classifications.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<Guid>> GetUseCasesNamingAsync(
        IReadOnlyCollection<string> classificationIdentifiers,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the relations of one ontology and returns what the catalogue then holds.
    /// </summary>
    /// <remarks>
    /// Only the rows of <paramref name="ontologyId"/> are touched. The others stay, because the
    /// platform loads several ontology files and they describe different parts of the world rather
    /// than successive versions of the same one.
    /// <para/>
    /// The view names and edge types are minted here rather than by the caller, over the merged
    /// catalogue. They have to be unique across every loaded ontology - two files are free to
    /// declare a property whose local name is the same, and each one still needs its own view.
    /// </remarks>
    /// <param name="ontologyId">The ontology these relations came from.</param>
    /// <param name="relations">Its relations. Empty removes the ontology.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<CatalogueSummary> ReplaceRelationsAsync(
        Guid ontologyId,
        IReadOnlyList<OntologyRelation> relations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuilds the resolved rights of one use case from the access rights and the guidelines.
    /// </summary>
    /// <remarks>
    /// Run after either side changes. Resolving at query time instead would mean every row level
    /// security check pays for the join; resolving here means it pays for one index lookup.
    /// <para/>
    /// A right is resolved against every guideline that defines its classification, by the
    /// property identifier. Joins the caller's transaction if there is one, as inside the access
    /// projection's handler; otherwise runs in its own. Writes only rows that change, in statements
    /// small enough for the command timeout.
    /// </remarks>
    /// <param name="useCaseId">The use case to rebuild.</param>
    /// <param name="classificationIdentifiers">
    /// Only these classifications, or all when null. A guideline event touches a few
    /// classifications, while a use case may have rights on hundreds of thousands of properties.
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many rows were inserted or changed.</returns>
    Task<int> RebuildVisiblePropertiesAsync(
        Guid useCaseId,
        IReadOnlyCollection<string>? classificationIdentifiers = null,
        CancellationToken cancellationToken = default);

    /// <summary>The edges of the given properties, under the edge type the catalogue names.</summary>
    /// <remarks>Holds the lock of the graph union until the caller's transaction ends.</remarks>
    /// <param name="propertyUris">The properties.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    IAsyncEnumerable<GraphEdge> TypedEdgesAsync(
        IReadOnlyCollection<string> propertyUris,
        CancellationToken cancellationToken = default);
}

/// <summary>What the relation catalogue holds after a change to it.</summary>
/// <param name="RelationCount">Rows across every loaded ontology.</param>
/// <param name="OntologyCount">How many ontologies those rows came from.</param>
/// <param name="EdgeTypes">Every edge type in the catalogue, which the graph store has to know.</param>
/// <param name="AddedProperties">
/// The properties that had no edge type before the change. Their edges are in Postgres only.
/// </param>
public sealed record CatalogueSummary(
    int RelationCount,
    int OntologyCount,
    IReadOnlyList<string> EdgeTypes,
    IReadOnlyList<string> AddedProperties);
