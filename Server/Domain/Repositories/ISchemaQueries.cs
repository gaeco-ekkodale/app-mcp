// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Schema;

namespace Gaeco.Mcp.Domain.Repositories;

/// <summary>
/// The read side of the catalogue: what a caller may ask about, and how current the answer is.
/// </summary>
/// <remarks>
/// The reduction to the caller happens inside these queries, not after them. A classification the
/// caller cannot read is never described, so the model never learns that it exists - that is the
/// first of the three layers, and the only one that also stops the model writing a query which was
/// never going to work.
/// </remarks>
public interface ISchemaQueries
{
    /// <summary>The use cases these groups have any rights in.</summary>
    /// <param name="userGroupIds">The caller's Keycloak groups.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<UseCaseSummary>> GetUseCasesAsync(
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken = default);

    /// <summary>The vocabulary of one use case, reduced to what these groups may read.</summary>
    /// <param name="useCaseId">The lens.</param>
    /// <param name="userGroupIds">The caller's Keycloak groups.</param>
    /// <param name="views">
    /// The views whose columns to list. Empty returns the index without them, which is what keeps
    /// the answer to a readable size when a classification carries two hundred of them.
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<SchemaDescription> DescribeAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        IReadOnlyList<string> views,
        CancellationToken cancellationToken = default);

    /// <summary>Just the column names of one caller's vocabulary, for the result filter.</summary>
    /// <param name="useCaseId">The lens.</param>
    /// <param name="userGroupIds">The caller's Keycloak groups.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<ColumnVocabulary> GetReadableColumnsAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken = default);

    /// <summary>The classifications whose nodes these groups may see in one use case.</summary>
    /// <param name="useCaseId">The lens.</param>
    /// <param name="userGroupIds">The caller's Keycloak groups.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<string>> GetVisibleClassificationsAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// How current the graph is: when the graph projection last saved its read position of a use
    /// case's state topic.
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<DateTimeOffset?> GetAsOfAsync(CancellationToken cancellationToken = default);
}
