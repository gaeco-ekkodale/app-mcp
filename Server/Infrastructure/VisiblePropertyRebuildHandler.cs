// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;

using Gaeco.Mcp.Domain.Repositories;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Rebuilds the resolved rights (<c>visible_property</c>) of a classification whenever the access
/// projection changes rights on it.
/// </summary>
/// <remarks>
/// Runs inside the transaction of the applied batch, on the projection's own context: the resolved
/// rights commit together with the rights and the checkpoint, or the batch is retried. A withdrawn
/// right that keeps working is the one kind of staleness this service must not have, so the rebuild
/// is not deferred.
/// <para/>
/// The rebuild covers the classification for every group of the use case, the unit it works in for
/// guideline events too. A first load brings every classification of a use case in one batch; the
/// repository splits that into statements of a bounded size.
/// </remarks>
public class VisiblePropertyRebuildHandler(ICatalogRepository catalog) : IAccessProjectionHandler
{
    /// <inheritdoc />
    public async Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken)
    {
        // User group changes resolve nothing here: visible_property is keyed by the group id, and
        // a caller's groups are resolved against the user groups on every call.
        var touched = changes.UpsertedClassificationRights
            .Select(c => (c.UseCaseId, c.ClassificationIdentifier))
            .Concat(changes.DeletedClassificationRights.Select(c => (c.UseCaseId, c.ClassificationIdentifier)))
            .Distinct()
            .GroupBy(c => c.UseCaseId, c => c.ClassificationIdentifier)
            .OrderBy(g => g.Key);

        // In id order, like the guideline ingest: each rebuild locks its use case until the batch
        // commits, and the same order keeps the two from deadlocking.
        foreach (var useCase in touched)
            await catalog.RebuildVisiblePropertiesAsync(useCase.Key, [.. useCase], cancellationToken);
    }
}
