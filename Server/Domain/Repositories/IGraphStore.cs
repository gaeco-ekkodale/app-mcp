// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Domain.Repositories;

/// <summary>
/// The topology, in a store that traverses it natively.
/// </summary>
/// <remarks>
/// It holds identity and classification and nothing else - the values live in Postgres, where the
/// row level security can reach them. That division is deliberate: this store exists for the one
/// thing Postgres is genuinely worse at, following adjacency to an unknown depth, and giving it
/// the properties as well would mean maintaining the rights model twice.
/// <para/>
/// The consequence is that a traversal here answers with identifiers, and those identifiers are
/// resolved back through Postgres - which is also where they pass through the policies. A caller
/// cannot reach a value by going around the side.
/// </remarks>
public interface IGraphStore
{
    /// <summary>Makes sure the types the ingest writes into exist.</summary>
    /// <param name="edgeTypes">The edge types named by the current ontology.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task EnsureSchemaAsync(IReadOnlyCollection<string> edgeTypes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every node and edge, leaving the types in place.
    /// </summary>
    /// <remarks>
    /// For a projection being rebuilt from the log. The topology is half of what this service
    /// projects, so clearing the Postgres side alone would leave a graph that agrees with nothing.
    /// </remarks>
    /// <param name="cancellationToken">Cancellation.</param>
    Task ClearAsync(CancellationToken cancellationToken = default);

    /// <summary>Records that nodes exist and what they are.</summary>
    /// <param name="nodes">The nodes.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpsertNodesAsync(IReadOnlyCollection<GraphNode> nodes, CancellationToken cancellationToken = default);

    /// <summary>Removes nodes and their edges.</summary>
    /// <param name="ids">The nodes.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task DeleteNodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>Records that edges exist.</summary>
    /// <param name="edges">The edges.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpsertEdgesAsync(IReadOnlyCollection<GraphEdge> edges, CancellationToken cancellationToken = default);

    /// <summary>Removes edges. The nodes stay.</summary>
    /// <param name="edges">The edges.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task DeleteEdgesAsync(IReadOnlyCollection<GraphEdge> edges, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a traversal over the visible nodes and returns the identifiers it found.
    /// </summary>
    /// <remarks>
    /// A traversal that would write is refused. Every path it matches is restricted to nodes of
    /// <paramref name="visibleClassifications"/> (see <c>CypherScope</c>); one that reads the graph
    /// other than through <c>MATCH</c> is refused with an <see cref="ArgumentException"/>.
    /// </remarks>
    /// <param name="cypher">The traversal, as the model wrote it.</param>
    /// <param name="parameters">
    /// The values it refers to - in practice the contents of a handle, never a literal list the
    /// model had to carry.
    /// </param>
    /// <param name="visibleClassifications">The classifications the caller may see in the use case.</param>
    /// <param name="maxRows">How many identifiers to take at most.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<Guid>> TraverseAsync(
        string cypher,
        IReadOnlyDictionary<string, object?> parameters,
        IReadOnlyCollection<string> visibleClassifications,
        int maxRows,
        CancellationToken cancellationToken = default);
}

/// <summary>A node of the topology.</summary>
/// <param name="Id">The node.</param>
/// <param name="ClassificationIdentifier">What it is an instance of.</param>
public readonly record struct GraphNode(Guid Id, string ClassificationIdentifier);

/// <summary>An edge of the topology.</summary>
/// <param name="SubjectId">The node it starts at.</param>
/// <param name="EdgeType">The edge type, as <c>OntologyRelation.EdgeType</c> names it.</param>
/// <param name="ObjectId">The node it points at.</param>
public readonly record struct GraphEdge(Guid SubjectId, string EdgeType, Guid ObjectId);
