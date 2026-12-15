// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;

using Gaeco.Graph.Contracts;
using Gaeco.Graph.Projection;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Derives the graph the tools query - <c>node</c>, <c>node_property</c>, <c>edge</c> and the
/// topology in the graph store - from the graph projection of the assigned use cases
/// (<see cref="IAssignedUseCases"/>).
/// </summary>
/// <remarks>
/// A use case is a lens, not a partition: its state topic holds the nodes and properties that use
/// case may read, and the union over the assigned use cases is the node. So a node is computed again
/// from every assigned use case whenever one of them changes it. A hidden use case (its topic no
/// longer visible) keeps its rows in the projection tables but counts for nothing here. Who sees
/// which part of the union is decided at query time by the row level security, and nowhere else.
/// <list type="bullet">
/// <item>A node is in the graph while at least one assigned use case holds it <c>Active</c>. Its
/// values are the union of what they hold; an explicitly empty value is stored as no value.</item>
/// <item>A relation is an edge while an assigned use case holds it and both of its ends are in the
/// graph. A node that appears releases the relations that waited for it.</item>
/// </list>
/// Runs in a transaction: the projection's batch (<see cref="GraphUnionHandler"/>), where the derived
/// rows commit with the state and its position, or a block of <see cref="GraphUnionVisibility"/>. An
/// advisory lock lets one of them write at a time. The graph store is outside that transaction; its
/// writes are idempotent.
/// <para/>
/// Node ids are GUIDs in this service. A node or relation end with another id is skipped and logged.
/// </remarks>
public sealed class GraphUnion(
    McpDbContext context,
    IGraphQueries graph,
    IGraphStore store,
    IAssignedUseCases assigned,
    ILogger<GraphUnion> logger)
{
    /// <summary>The key of the advisory lock the union is written under.</summary>
    private const long LockKey = 0x6d63_7075_6e69_6f6e; // "mcpunion"

    /// <summary>Computes the given nodes and relations again from the assigned use cases.</summary>
    /// <param name="useCaseId">The use case that changed them; without <paramref name="useCases"/> it counts as assigned.</param>
    /// <param name="nodeKeys">The node keys.</param>
    /// <param name="relations">The relation keys.</param>
    /// <param name="useCases">The use cases to compute from; by default the assigned ones.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <remarks>Call inside a transaction; the lock is held until it ends.</remarks>
    public async Task SyncAsync(
        Guid useCaseId,
        IReadOnlyCollection<string> nodeKeys,
        IEnumerable<RelationKey> relations,
        IReadOnlyCollection<Guid>? useCases,
        CancellationToken cancellationToken)
    {
        await LockAsync(context, cancellationToken);

        var visible = useCases?.ToArray() ?? await AssignedAsync(useCaseId, cancellationToken);

        var appeared = await SyncNodesAsync(
            useCaseId, visible, nodeKeys.Distinct(StringComparer.Ordinal).ToList(), cancellationToken);

        var keys = relations.ToHashSet();

        if (appeared.Count > 0)
        {
            var appearedKeys = appeared.ToArray();

            var waiting = await graph.Relations
                .Where(r => visible.Contains(r.UseCaseId)
                            && (appearedKeys.Contains(r.Subject) || appearedKeys.Contains(r.Object)))
                .Select(r => new { r.Subject, r.Predicate, r.Object })
                .Distinct()
                .ToListAsync(cancellationToken);

            keys.UnionWith(waiting.Select(r => new RelationKey(r.Subject, r.Predicate, r.Object)));
        }

        await SyncEdgesAsync(useCaseId, visible, keys, cancellationToken);
    }

    /// <summary>Takes the lock the union is written under, until the transaction ends.</summary>
    /// <param name="context">The context whose transaction holds the lock.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    internal static Task LockAsync(McpDbContext context, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", cancellationToken);

    /// <summary>The assigned use cases and the one whose batch is applied.</summary>
    /// <remarks>
    /// The projection calls no handler for a hidden use case, so the batch's own one is read. Until
    /// the assigned use cases are listed, those the union holds count as well; a hidden one among
    /// them is then taken out by <see cref="GraphUnionVisibility"/>.
    /// </remarks>
    private async Task<Guid[]> AssignedAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        var current = assigned.Current;
        var visible = current.UseCases.ToHashSet();
        visible.Add(useCaseId);

        if (!current.Listed)
            visible.UnionWith(await context.UnionUseCases.AsNoTracking().Select(u => u.UseCaseId).ToListAsync(cancellationToken));

        return [.. visible];
    }

    /// <summary>Computes the given nodes again from the visible use cases.</summary>
    /// <returns>The keys of the nodes that were not in the graph before.</returns>
    private async Task<IReadOnlyCollection<string>> SyncNodesAsync(
        Guid useCaseId, Guid[] visible, IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
            return [];

        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);

        foreach (var key in keys)
        {
            if (Guid.TryParse(key, out var id))
                ids[key] = id;
        }

        LogSkipped(useCaseId, "node", keys.Where(k => !ids.ContainsKey(k)).ToList());

        if (ids.Count == 0)
            return [];

        var keyArray = ids.Keys.ToArray();

        // Ordered by use case, so that the union takes a value from the same use case every time.
        var rows = await graph.Nodes
            .Where(n => visible.Contains(n.UseCaseId) && keyArray.Contains(n.NodeId) && n.Status == NodeStatus.Active)
            .OrderBy(n => n.UseCaseId)
            .Select(n => new { n.NodeId, n.Classification, n.Values })
            .ToListAsync(cancellationToken);

        var idArray = ids.Values.ToArray();

        var existing = await context.Nodes
            .AsNoTracking()
            .Where(n => idArray.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, n => n.ClassificationIdentifier, cancellationToken);

        var held = new HashSet<Guid>();
        var nodes = new List<(Guid Id, string Classification, string? Name)>();
        var properties = new List<(Guid NodeId, string Identifier, string Value)>();
        var appeared = new List<string>();

        foreach (var node in rows.GroupBy(r => r.NodeId, StringComparer.Ordinal))
        {
            var id = ids[node.Key];
            var classification = node.First().Classification;
            held.Add(id);

            if (existing.TryGetValue(id, out var current) && !string.Equals(current, classification, StringComparison.Ordinal))
            {
                // The contract never reclassifies a node; a node that seems to would silently change
                // which rights govern it, so it keeps its class here.
                logger.LogWarning(
                    "Node {NodeId} keeps its classification {Current}; a use case holds it as {Proposed}.",
                    id, current, classification);
                continue;
            }

            var values = new SortedDictionary<string, string>(StringComparer.Ordinal);

            foreach (var row in node)
                MergeValues(row.Values, values);

            var name = values.FirstOrDefault(v => IsNameProperty(v.Key)).Value;

            nodes.Add((id, classification, name));
            properties.AddRange(values.Select(v => (id, v.Key, v.Value)));

            if (!existing.ContainsKey(id))
                appeared.Add(node.Key);
        }

        var removed = existing.Keys.Where(id => !held.Contains(id)).ToArray();

        if (removed.Length > 0)
        {
            // node_property and edge go with the node by foreign key.
            await context.Database.ExecuteSqlAsync(
                $"DELETE FROM node WHERE id = ANY({removed})", cancellationToken);

            await store.DeleteNodesAsync(removed, cancellationToken);
        }

        if (nodes.Count == 0)
            return appeared;

        var nodeIds = nodes.Select(n => n.Id).ToArray();
        var classifications = nodes.Select(n => n.Classification).ToArray();
        var names = nodes.Select(n => n.Name).ToArray();

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO node (id, classification_identifier, name, updated_at)
             SELECT u.id, u.classification, u.name, now()
               FROM unnest({nodeIds}::uuid[], {classifications}::text[], {names}::text[])
                    AS u(id, classification, name)
             ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, updated_at = EXCLUDED.updated_at
             """, cancellationToken);

        var propertyNodes = properties.Select(p => p.NodeId).ToArray();
        var propertyIdentifiers = properties.Select(p => p.Identifier).ToArray();
        var propertyValues = properties.Select(p => p.Value).ToArray();

        await context.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM node_property p
              WHERE p.node_id = ANY({nodeIds})
                AND NOT EXISTS (
                    SELECT 1
                      FROM unnest({propertyNodes}::uuid[], {propertyIdentifiers}::text[])
                           AS k(node_id, property_identifier)
                     WHERE k.node_id = p.node_id AND k.property_identifier = p.property_identifier)
             """, cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO node_property (node_id, classification_identifier, property_identifier, value)
             SELECT u.node_id, n.classification_identifier, u.property_identifier, u.value
               FROM unnest({propertyNodes}::uuid[], {propertyIdentifiers}::text[], {propertyValues}::text[])
                    AS u(node_id, property_identifier, value)
               JOIN node n ON n.id = u.node_id
             ON CONFLICT (node_id, property_identifier) DO UPDATE SET value = EXCLUDED.value
              WHERE node_property.value IS DISTINCT FROM EXCLUDED.value
             """, cancellationToken);

        await store.UpsertNodesAsync(
            [.. nodes.Where(n => !existing.ContainsKey(n.Id)).Select(n => new GraphNode(n.Id, n.Classification))],
            cancellationToken);

        return appeared;
    }

    /// <summary>Draws or removes the edges of the given relations.</summary>
    private async Task SyncEdgesAsync(
        Guid useCaseId, Guid[] visible, IReadOnlyCollection<RelationKey> relations, CancellationToken cancellationToken)
    {
        if (relations.Count == 0)
            return;

        var candidates = new List<(RelationKey Key, Guid Subject, Guid Object)>(relations.Count);
        var skipped = new List<string>();

        foreach (var relation in relations)
        {
            if (Guid.TryParse(relation.Subject, out var subject) && Guid.TryParse(relation.Object, out var @object))
                candidates.Add((relation, subject, @object));
            else
                skipped.Add($"{relation.Subject} {relation.Predicate} {relation.Object}");
        }

        LogSkipped(useCaseId, "relation", skipped);

        if (candidates.Count == 0)
            return;

        var subjects = candidates.Select(c => c.Key.Subject).ToArray();
        var predicates = candidates.Select(c => c.Key.Predicate).ToArray();
        var objects = candidates.Select(c => c.Key.Object).ToArray();
        var subjectIds = candidates.Select(c => c.Subject).ToArray();
        var objectIds = candidates.Select(c => c.Object).ToArray();

        // What should be an edge: a visible use case holds the relation, and both ends are in the graph.
        var wanted = await context.Database
            .SqlQuery<EdgeKeyRow>(
                $"""
                 SELECT c.subject_id AS "SubjectId", c.property_uri AS "PropertyUri", c.object_id AS "ObjectId"
                   FROM unnest({subjects}::text[], {predicates}::text[], {objects}::text[],
                               {subjectIds}::uuid[], {objectIds}::uuid[])
                        AS c(subject, property_uri, object, subject_id, object_id)
                  WHERE EXISTS (SELECT 1 FROM graph_relation r
                                 WHERE r.use_case_id = ANY({visible})
                                   AND r.subject = c.subject COLLATE "C"
                                   AND r.predicate = c.property_uri COLLATE "C"
                                   AND r.object = c.object COLLATE "C")
                    AND EXISTS (SELECT 1 FROM node n WHERE n.id = c.subject_id)
                    AND EXISTS (SELECT 1 FROM node n WHERE n.id = c.object_id)
                 """)
            .ToListAsync(cancellationToken);

        var current = await context.Database
            .SqlQuery<EdgeKeyRow>(
                $"""
                 SELECT e.subject_id AS "SubjectId", e.property_uri AS "PropertyUri", e.object_id AS "ObjectId"
                   FROM edge e
                   JOIN unnest({subjectIds}::uuid[], {predicates}::text[], {objectIds}::uuid[])
                        AS c(subject_id, property_uri, object_id)
                     ON e.subject_id = c.subject_id AND e.property_uri = c.property_uri AND e.object_id = c.object_id
                 """)
            .ToListAsync(cancellationToken);

        var wantedKeys = wanted.Select(EdgeKey).ToHashSet();
        var currentKeys = current.Select(EdgeKey).ToHashSet();

        var drawn = wantedKeys.Except(currentKeys).ToList();
        var dropped = currentKeys.Except(wantedKeys).ToList();

        if (drawn.Count == 0 && dropped.Count == 0)
            return;

        if (drawn.Count > 0)
        {
            var s = drawn.Select(e => e.Subject).ToArray();
            var p = drawn.Select(e => e.Property).ToArray();
            var o = drawn.Select(e => e.Object).ToArray();

            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO edge (subject_id, property_uri, object_id, subject_classification, object_classification)
                 SELECT d.subject_id, d.property_uri, d.object_id,
                        subject_node.classification_identifier, object_node.classification_identifier
                   FROM unnest({s}::uuid[], {p}::text[], {o}::uuid[]) AS d(subject_id, property_uri, object_id)
                   JOIN node subject_node ON subject_node.id = d.subject_id
                   JOIN node object_node ON object_node.id = d.object_id
                 ON CONFLICT DO NOTHING
                 """, cancellationToken);
        }

        if (dropped.Count > 0)
        {
            var s = dropped.Select(e => e.Subject).ToArray();
            var p = dropped.Select(e => e.Property).ToArray();
            var o = dropped.Select(e => e.Object).ToArray();

            await context.Database.ExecuteSqlAsync(
                $"""
                 DELETE FROM edge e
                  USING unnest({s}::uuid[], {p}::text[], {o}::uuid[]) AS d(subject_id, property_uri, object_id)
                  WHERE e.subject_id = d.subject_id AND e.property_uri = d.property_uri AND e.object_id = d.object_id
                 """, cancellationToken);
        }

        // The edge type comes from the ontology catalogue, so the ingest and a traversal written
        // against describe_schema use the same name. A property the ontology does not know has none;
        // its edges are kept in Postgres only.
        var properties = drawn.Concat(dropped).Select(e => e.Property).Distinct(StringComparer.Ordinal).ToArray();

        var edgeTypes = (await context.OntologyRelations
                .AsNoTracking()
                .Where(r => properties.Contains(r.PropertyUri))
                .Select(r => new { r.PropertyUri, r.EdgeType })
                .Distinct()
                .ToListAsync(cancellationToken))
            .GroupBy(r => r.PropertyUri, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => r.EdgeType).Min(StringComparer.Ordinal)!, StringComparer.Ordinal);

        await store.UpsertEdgesAsync(Typed(drawn, edgeTypes), cancellationToken);
        await store.DeleteEdgesAsync(Typed(dropped, edgeTypes), cancellationToken);
    }

    private static List<GraphEdge> Typed(
        IEnumerable<(Guid Subject, string Property, Guid Object)> edges, Dictionary<string, string> edgeTypes) =>
        [
            .. edges
                .Where(e => edgeTypes.ContainsKey(e.Property))
                .Select(e => new GraphEdge(e.Subject, edgeTypes[e.Property], e.Object))
        ];

    private void LogSkipped(Guid useCaseId, string kind, IReadOnlyList<string> skipped)
    {
        if (skipped.Count > 0)
        {
            logger.LogWarning(
                "Use case {UseCaseId}: {Count} {Kind} change(s) skipped, their node ids are no GUIDs (e.g. {Example}).",
                useCaseId, skipped.Count, kind, skipped[0]);
        }
    }

    /// <summary>Adds the values of one use case that the union does not hold yet.</summary>
    /// <param name="json">The <c>Values</c> of the node state: property identifier to string or null.</param>
    /// <param name="values">The union so far.</param>
    internal static void MergeValues(string json, IDictionary<string, string> values)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind != JsonValueKind.Object)
            return;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
                values.TryAdd(property.Name, property.Value.GetString()!);
        }
    }

    /// <summary>
    /// Whether a property is the one whose value belongs on <see cref="Node.Name"/>.
    /// </summary>
    /// <remarks>
    /// Matched by local name rather than by full URI: IBPDI names the property per classification
    /// (<c>…/2.0/Building/Name</c>, <c>…/IfcWall/Name</c>), so a list of URIs would grow with every
    /// class. <c>StreetName</c> and <c>LongName</c> do not match; the comparison is on the whole
    /// segment.
    /// </remarks>
    internal static bool IsNameProperty(string propertyIdentifier)
    {
        var cut = propertyIdentifier.LastIndexOfAny(['/', '#', ':']);

        var local = cut >= 0 && cut < propertyIdentifier.Length - 1
            ? propertyIdentifier[(cut + 1)..]
            : propertyIdentifier;

        return string.Equals(local, "Name", StringComparison.OrdinalIgnoreCase);
    }

    private static (Guid Subject, string Property, Guid Object) EdgeKey(EdgeKeyRow edge) =>
        (edge.SubjectId, edge.PropertyUri, edge.ObjectId);

    private sealed class EdgeKeyRow
    {
        public Guid SubjectId { get; init; }
        public string PropertyUri { get; init; } = string.Empty;
        public Guid ObjectId { get; init; }
    }

}

/// <summary>A relation of the graph projection by its key.</summary>
public readonly record struct RelationKey(string Subject, string Predicate, string Object);
