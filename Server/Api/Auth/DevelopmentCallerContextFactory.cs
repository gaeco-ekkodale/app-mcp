// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;

using Gaeco.Mcp.Api.Options;
using Gaeco.Mcp.Domain;

using Microsoft.Extensions.Options;

namespace Gaeco.Mcp.Api.Auth;

/// <summary>
/// Stands in for Keycloak while there is no Keycloak.
/// </summary>
/// <remarks>
/// It replaces one thing and one thing only: where the caller's identity comes from. Everything
/// downstream is untouched - the groups still become the lens, the policies still decide
/// what is visible, and a group with no rights still sees nothing. What it does not do is let you
/// test whether the real token path works, which is the part it is standing in for.
/// <para/>
/// Registered only when <c>Development:BypassAuthentication</c> is set and the environment really
/// is Development; <c>Program</c> refuses to start otherwise.
/// </remarks>
public class DevelopmentCallerContextFactory(
    IHttpContextAccessor httpContextAccessor,
    IOptions<DevelopmentOptions> developmentOptions,
    ILogger<DevelopmentCallerContextFactory> logger) : ICallerContextFactory
{
    private const string SessionHeader = "Mcp-Session-Id";

    private readonly DevelopmentOptions _development = developmentOptions.Value;
    private readonly ConcurrentDictionary<string, Guid> _useCases = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<CallerContext> CurrentAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = SessionIdOf();

        _useCases.TryGetValue(sessionId, out var useCaseId);

        logger.LogDebug(
            "Development caller {Subject} with {Count} groups on session {Session}.",
            _development.Subject, _development.UserGroupIds.Count, sessionId);

        return Task.FromResult(new CallerContext(
            _development.Subject,
            sessionId,
            _development.UserGroupIds,
            useCaseId == Guid.Empty ? null : useCaseId));
    }

    /// <inheritdoc />
    public void ChooseUseCase(string sessionId, Guid useCaseId) => _useCases[sessionId] = useCaseId;

    /// <inheritdoc />
    public void Forget(string sessionId) => _useCases.TryRemove(sessionId, out _);

    private string SessionIdOf()
    {
        var context = httpContextAccessor.HttpContext;

        if (context is not null
            && context.Request.Headers.TryGetValue(SessionHeader, out var header)
            && !string.IsNullOrEmpty(header))
        {
            return header.ToString();
        }

        return "development";
    }
}
