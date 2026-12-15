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

namespace Gaeco.Mcp.Api.Auth;

/// <summary>
/// Turns the group names in a token into the Keycloak group identifiers the rights are keyed by.
/// </summary>
public interface IUserGroupProvider
{
    /// <summary>The group identifiers of the groups named in this token.</summary>
    /// <param name="groupNames">The values of the <c>groups</c> claim.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<Guid>> ResolveAsync(
        IReadOnlyCollection<string> groupNames, CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves group names against the user groups Gaeco.Access.Projection keeps in this service's
/// database (<c>gaeco_access_user_group</c>).
/// </summary>
/// <remarks>
/// A claim starting with <c>/</c> is a full path (<c>/Portfolio/Controlling</c>) and matches that
/// group exactly; any other claim matches a top-level group by name. The comparison is ordinal.
/// <para/>
/// A group the projection does not know is left out and logged. It stays unresolved until its
/// <c>UserGroupUpserted</c> event has been applied, so right after a fresh start a valid token can
/// resolve to fewer groups than it names. A database failure throws: an empty group list looks
/// exactly like a user with no rights.
/// <para/>
/// The catalog is scoped and this runs from the singleton caller context factory, so every call
/// gets a scope - and a DbContext - of its own rather than sharing the request's.
/// </remarks>
public class UserGroupProvider(
    IServiceScopeFactory scopeFactory,
    ILogger<UserGroupProvider> logger) : IUserGroupProvider
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ResolveAsync(
        IReadOnlyCollection<string> groupNames, CancellationToken cancellationToken = default)
    {
        if (groupNames.Count == 0)
            return [];

        await using var scope = scopeFactory.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IAccessCatalog>();

        var resolved = await catalog.ResolveUserGroupIdsAsync(groupNames, cancellationToken);

        // The catalog returns ids only. A path names at most one group, and a bare name is the path
        // of a top-level group, so fewer ids than distinct paths means a claim matched nothing.
        var claimedPaths = groupNames
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name.StartsWith('/') ? name : "/" + name)
            .Distinct(StringComparer.Ordinal)
            .Count();

        if (resolved.Count < claimedPaths)
        {
            logger.LogWarning(
                "{Resolved} of the {Claimed} groups in the token [{Groups}] match a projected user group.",
                resolved.Count, claimedPaths, string.Join(", ", groupNames));
        }

        return resolved;
    }
}
