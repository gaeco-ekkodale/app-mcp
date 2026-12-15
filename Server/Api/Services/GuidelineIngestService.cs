// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Domain.Schema;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// Keeps the classification vocabulary current from the guideline projection
/// (Gaeco.Guideline.Projection).
/// </summary>
/// <remarks>
/// Covers every guideline on the platform; which classifications a use case speaks of is decided
/// by its access rights. Runs in the projection's batch transaction, so the catalogue commits with
/// the projection and its read position.
/// </remarks>
public class GuidelineIngestService(
    ICatalogRepository catalog,
    IViewRefresh viewRefresh,
    ILogger<GuidelineIngestService> logger) : IGuidelineProjectionHandler
{
    /// <inheritdoc />
    public async Task OnBatchAppliedAsync(GuidelineChanges changes, CancellationToken cancellationToken)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);

        // Of each key only the last message of the batch is reported, so a key is in one list only.
        // Deletions first: a guideline deleted and published again in one batch keeps the
        // classifications that came after its tombstone.
        foreach (var deleted in changes.DeletedGuidelines)
            changed.UnionWith(await catalog.DeleteGuidelineAsync(deleted.GuidelineId, cancellationToken));

        // Includes the classifications a guideline only references: the projection holds the ones
        // it lists.
        foreach (var deleted in changes.DeletedClassifications)
        {
            changed.UnionWith(await catalog.DeleteGuidelineClassificationAsync(
                deleted.GuidelineId, deleted.ClassificationIdentifier, cancellationToken));
        }

        foreach (var upserted in changes.UpsertedClassifications)
        {
            var projected = Project(upserted.GuidelineId, upserted.Classification);

            if (projected is null)
            {
                logger.LogError("Guideline {GuidelineId} sent a classification without an identifier.", upserted.GuidelineId);
                continue;
            }

            changed.UnionWith(await catalog.ReplaceGuidelineClassificationAsync(
                projected.Value.Classification, projected.Value.Entries, cancellationToken));
        }

        await FollowAsync([.. changed], cancellationToken);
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

    /// <summary>
    /// Brings what depends on the catalogue up to date with a change to it.
    /// </summary>
    /// <remarks>
    /// The resolved rights follow immediately, for the use cases whose rights name a changed
    /// classification: a withdrawn property that stays readable is the one kind of staleness this
    /// service must not have. The views follow once per burst of events; see
    /// <see cref="ViewRefreshScheduler"/>.
    /// <para/>
    /// Access rights and nodes are never deleted here: both are copies of what other services
    /// publish and withdraw. Until then, a right on a classification no guideline defines resolves
    /// to nothing.
    /// </remarks>
    private async Task FollowAsync(IReadOnlyList<string> changed, CancellationToken cancellationToken)
    {
        if (changed.Count == 0)
            return;

        viewRefresh.MarkStale();

        var useCases = await catalog.GetUseCasesNamingAsync(changed, cancellationToken);

        // In id order, like the access projection: each rebuild locks its use case until the batch
        // commits, and the same order keeps the two from deadlocking.
        foreach (var useCaseId in useCases.Order())
            await catalog.RebuildVisiblePropertiesAsync(useCaseId, changed, cancellationToken);
    }

    /// <summary>
    /// Flattens one classification of an event into the rows this service keeps per guideline.
    /// </summary>
    /// <remarks>
    /// The SQL type is decided here. View and column names are minted by the catalogue, because they
    /// have to be unique across every guideline.
    /// <para/>
    /// A classification property is skipped unless both its own identifier and its property's are
    /// set, since rights and state values are keyed by them. Of a repeated classification property
    /// identifier only the first is kept.
    /// </remarks>
    /// <param name="guidelineId">The guideline.</param>
    /// <param name="classification">The classification from the event.</param>
    /// <returns>Null when the classification has no identifier.</returns>
    public static (GuidelineClassification Classification, IReadOnlyList<GuidelineEntry> Entries)?
        Project(Guid guidelineId, ClassificationContent classification)
    {
        var identifier = classification.Identifier;

        if (string.IsNullOrWhiteSpace(identifier))
            return null;

        var projected = new GuidelineClassification
        {
            GuidelineId = guidelineId,
            ClassificationIdentifier = identifier,
            DisplayName = string.IsNullOrWhiteSpace(classification.Name) ? identifier : classification.Name,
            Description = classification.Description
        };

        var entries = new List<GuidelineEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordinal = 0;

        foreach (var assignment in classification.Properties ?? [])
        {
            var position = ordinal++;
            var property = assignment.Property;
            var propertyIdentifier = property?.Identifier;

            if (property is null
                || string.IsNullOrWhiteSpace(propertyIdentifier)
                || string.IsNullOrWhiteSpace(assignment.Identifier)
                || !seen.Add(assignment.Identifier))
                continue;

            entries.Add(new GuidelineEntry
            {
                GuidelineId = guidelineId,
                ClassificationIdentifier = identifier,
                ClassificationPropertyId = assignment.Identifier,
                PropertyIdentifier = propertyIdentifier,
                Ordinal = position,
                DisplayName = string.IsNullOrWhiteSpace(property.Name) ? propertyIdentifier : property.Name,
                DataType = SqlNaming.DataType(property.StorageType),
                EnumValues = EnumValuesOf(property),
                Description = property.Description
            });
        }

        return (projected, entries);
    }

    /// <summary>
    /// The permitted values of an enumerated property.
    /// </summary>
    /// <remarks>
    /// Worth carrying into the schema: a model told that a status is one of four words writes a
    /// query that matches, instead of guessing at a spelling and getting an empty result it cannot
    /// explain.
    /// </remarks>
    private static string[]? EnumValuesOf(PropertyContent property)
    {
        if (property.Enums is not { Count: > 0 } enums)
            return null;

        var values = enums
            .SelectMany(e => e.Values?.Values ?? Enumerable.Empty<string>())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return values.Length == 0 ? null : values;
    }
}
