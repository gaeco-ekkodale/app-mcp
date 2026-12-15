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

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Settles the identifier of this copy of the projection; see <see cref="ProjectionIdentity"/>.
/// </summary>
public interface IProjectionIdentityProvider
{
    /// <summary>Reads the identifier, minting one if the database has never been used before.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns><c>true</c> when it was minted just now, meaning the projection is empty.</returns>
    Task<bool> EnsureAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class ProjectionIdentityProvider(
    IServiceScopeFactory scopeFactory,
    ILogger<ProjectionIdentityProvider> logger) : IProjectionIdentityProvider
{
    /// <inheritdoc />
    public async Task<bool> EnsureAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

        var existing = await context.Set<ProjectionIdentity>()
            .AsNoTracking()
            .OrderBy(i => i.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            logger.LogInformation(
                "Projection {Identity}, started {Created:u}.", existing.Id, existing.CreatedAt);

            return false;
        }

        var minted = new ProjectionIdentity { Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow };

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var cleared = await ClearProjectionAsync(context, cancellationToken);

        context.Set<ProjectionIdentity>().Add(minted);
        await context.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        // After the commit, not inside it. The graph store has no part in a Postgres transaction,
        // so putting it before the commit would only mean clearing a graph whose projection then
        // failed to roll over - and a cleared graph beside a kept projection is worse than the
        // other way round, which the replay repairs.
        await scope.ServiceProvider.GetRequiredService<IGraphStore>().ClearAsync(cancellationToken);

        // Worth a warning rather than an info line: every topic is about to be read from the
        // beginning, which on a large log is a long first start.
        logger.LogWarning(
            "New projection {Identity}. Every topic is replayed from the beginning.", minted.Id);

        if (cleared)
        {
            logger.LogWarning(
                "The projection was not empty and has been cleared. A new identity means every " +
                "topic is read from the start, and rows from a previous run would not be replaced " +
                "by that - only added to.");
        }

        return true;
    }

    /// <summary>
    /// Empties every table the projection is built from.
    /// </summary>
    /// <remarks>
    /// A missing identity row and a populated projection is the state a database lands in when it
    /// is restored, copied, or partly rebuilt by hand. Minting an identity there and replaying
    /// from the beginning does not reproduce that state - it merges a full replay into whatever
    /// was already there, and anything the log has since deleted survives the merge because a
    /// deletion only removes what the replay has by then put back.
    /// <para/>
    /// So the projection is emptied instead. It is derived data and the log is the original, which
    /// is exactly what makes this safe: the next few minutes rebuild it.
    /// <para/>
    /// The graph state of the use cases (<c>graph_*</c>, <c>union_use_case</c>), the access rights and user groups
    /// (<c>gaeco_access_*</c>), the use cases (<c>gaeco_usecase_*</c>), the guidelines
    /// (<c>gaeco_guideline_*</c>) and the ontologies (<c>gaeco_ontology_*</c>) go too, checkpoints
    /// included: emptying the checkpoints is what makes the topics replay. Keeping them would
    /// leave <c>visible_property</c> to be rebuilt from rights - and the caller's groups to be
    /// resolved against groups - of a database that was restored or copied, which is the state
    /// this method exists to get rid of.
    /// <para/>
    /// <c>projection_identity</c> is not in the list, for obvious reasons, and neither are the
    /// generated views - they are recreated from the catalogue once guideline events are applied.
    /// </remarks>
    private static async Task<bool> ClearProjectionAsync(
        McpDbContext context, CancellationToken cancellationToken)
    {
        var populated = await context.Database
            .SqlQueryRaw<bool>(
                """
                SELECT EXISTS (SELECT 1 FROM node)
                    OR EXISTS (SELECT 1 FROM graph_node)
                    OR EXISTS (SELECT 1 FROM gaeco_access_classification_rights)
                    OR EXISTS (SELECT 1 FROM gaeco_access_user_group)
                    OR EXISTS (SELECT 1 FROM gaeco_usecase_use_case)
                    OR EXISTS (SELECT 1 FROM gaeco_guideline_classification)
                    OR EXISTS (SELECT 1 FROM gaeco_ontology_ontology)
                    OR EXISTS (SELECT 1 FROM guideline_classification) AS "Value"
                """)
            .SingleAsync(cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            TRUNCATE node, node_property, edge, union_use_case,
                     graph_node, graph_relation, graph_batch, graph_checkpoint,
                     gaeco_access_classification_rights, gaeco_access_classification_rights_rebuild,
                     gaeco_access_user_group, gaeco_access_user_group_rebuild,
                     gaeco_access_checkpoint, visible_property,
                     gaeco_usecase_use_case, gaeco_usecase_use_case_rebuild, gaeco_usecase_checkpoint,
                     gaeco_guideline_guideline, gaeco_guideline_classification,
                     gaeco_guideline_classification_property, gaeco_guideline_property,
                     gaeco_guideline_property_set, gaeco_guideline_property_references,
                     gaeco_guideline_property_set_references, gaeco_guideline_guideline_rebuild,
                     gaeco_guideline_classification_rebuild, gaeco_guideline_checkpoint,
                     gaeco_ontology_ontology, gaeco_ontology_class, gaeco_ontology_subclass_of,
                     gaeco_ontology_predicate, gaeco_ontology_relation_class,
                     gaeco_ontology_ontology_rebuild, gaeco_ontology_checkpoint,
                     guideline_classification, guideline_entry,
                     classification, classification_property,
                     ontology_relation
            RESTART IDENTITY CASCADE
            """, cancellationToken);

        return populated;
    }
}
