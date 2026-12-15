// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Projection;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>Brings the graph union (<see cref="GraphUnion"/>) up to date in each batch of the graph projection.</summary>
public sealed class GraphUnionHandler(GraphUnion union) : IGraphProjectionHandler
{
    /// <inheritdoc />
    public Task OnBatchAppliedAsync(GraphChanges changes, CancellationToken cancellationToken)
    {
        var nodeKeys = changes.UpsertedNodes.Select(c => c.NodeId)
            .Concat(changes.DeletedNodes.Select(c => c.NodeId))
            .ToList();

        var relations = changes.UpsertedRelations.Select(r => new RelationKey(r.Subject, r.Predicate, r.Object))
            .Concat(changes.DeletedRelations.Select(r => new RelationKey(r.Subject, r.Predicate, r.Object)));

        return union.SyncAsync(changes.UseCaseId, nodeKeys, relations, useCases: null, cancellationToken);
    }
}
