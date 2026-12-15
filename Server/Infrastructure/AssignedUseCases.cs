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

/// <summary>
/// The use cases assigned to this service: the admin assigns them in PlatformConfig, which lets the
/// Kafka client read their state topics. The tools work in these only, on top of the access rights,
/// and the graph union holds these only. A use case whose topic the client no longer sees is hidden:
/// it is not among them, although its rows stay in the projection tables.
/// </summary>
public interface IAssignedUseCases
{
    /// <summary>The assigned use cases as the graph projection sees them now.</summary>
    AssignedUseCaseState Current { get; }
}

/// <summary>A snapshot of the assigned use cases.</summary>
/// <param name="UseCases">The use cases whose state topics the graph projection reads.</param>
/// <param name="Listed">
/// Whether <paramref name="UseCases"/> is complete. Before, the reader has not been given its topics
/// yet (start, restart after an error) and may know only some of them.
/// </param>
public sealed record AssignedUseCaseState(IReadOnlySet<Guid> UseCases, bool Listed)
{
    /// <summary>Why the use case cannot be worked in, or <c>null</c> if it is assigned.</summary>
    /// <param name="useCaseId">The use case.</param>
    public string? Refusal(Guid useCaseId) =>
        UseCases.Contains(useCaseId) ? null
        : Listed ? $"Use case {useCaseId} is not assigned to this service. The platform admin assigns " +
                   "use cases to apps in PlatformConfig; call list_use_cases for the ones you can use."
        : StillListing;

    /// <summary>The answer while the assigned use cases are not known completely.</summary>
    public const string StillListing =
        "This service is still finding out which use cases are assigned to it. Try again in a few seconds.";
}

/// <inheritdoc />
public sealed class AssignedUseCases(IGraphProjectionProgress progress) : IAssignedUseCases
{
    /// <inheritdoc />
    public AssignedUseCaseState Current
    {
        get
        {
            var current = progress.Current;
            return new AssignedUseCaseState(current.UseCases.ToHashSet(), current.Listed);
        }
    }
}
