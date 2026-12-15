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
using System.Security.Claims;

using Gaeco.Mcp.Domain;

namespace Gaeco.Mcp.Api.Auth;

/// <summary>
/// Works out who is asking, and through which lens, from the request rather than from the query.
/// </summary>
public interface ICallerContextFactory
{
    /// <summary>The caller behind the request currently being handled.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<CallerContext> CurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>Fixes the use case for the rest of this conversation.</summary>
    /// <param name="sessionId">The MCP session.</param>
    /// <param name="useCaseId">The chosen use case.</param>
    void ChooseUseCase(string sessionId, Guid useCaseId);

    /// <summary>Forgets the choice, when a conversation ends.</summary>
    /// <param name="sessionId">The MCP session.</param>
    void Forget(string sessionId);
}

/// <inheritdoc />
public class CallerContextFactory(
    IHttpContextAccessor httpContextAccessor,
    IUserGroupProvider userGroupProvider) : ICallerContextFactory
{
    /// <summary>
    /// The header the Streamable HTTP transport identifies a conversation by.
    /// </summary>
    private const string SessionHeader = "Mcp-Session-Id";

    /// <summary>
    /// The chosen lens, per conversation.
    /// </summary>
    /// <remarks>
    /// In memory, and therefore per instance. That is a real limit: two replicas behind a load
    /// balancer would each hold half the conversations. It is also the same limit the pinned reader
    /// connection has, and a handle cannot be moved between processes either, so the session has to
    /// stick to one instance whatever this dictionary does.
    /// </remarks>
    private readonly ConcurrentDictionary<string, Guid> _useCases = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<CallerContext> CurrentAsync(CancellationToken cancellationToken = default)
    {
        var context = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("No request is being handled.");

        var user = context.User;

        if (user.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("The request carries no valid access token.");

        var subject = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue("sub")
            ?? throw new UnauthorizedAccessException("The token names no subject.");

        var sessionId = SessionIdOf(context, subject);

        var groupNames = user.FindAll("groups").Select(c => c.Value).ToArray();
        var groups = await userGroupProvider.ResolveAsync(groupNames, cancellationToken);

        _useCases.TryGetValue(sessionId, out var useCaseId);

        return new CallerContext(
            subject,
            sessionId,
            groups,
            useCaseId == Guid.Empty ? null : useCaseId);
    }

    /// <inheritdoc />
    public void ChooseUseCase(string sessionId, Guid useCaseId) => _useCases[sessionId] = useCaseId;

    /// <inheritdoc />
    public void Forget(string sessionId) => _useCases.TryRemove(sessionId, out _);

    /// <summary>
    /// The conversation this request belongs to.
    /// </summary>
    /// <remarks>
    /// The transport supplies a session header on every request after initialize. A client that
    /// does not - a stateless one - falls back to the subject, which keeps handles and the chosen
    /// lens working per user instead of per conversation. Less precise, but never shared across
    /// people, which is the property that matters.
    /// </remarks>
    private static string SessionIdOf(HttpContext context, string subject) =>
        context.Request.Headers.TryGetValue(SessionHeader, out var header) && !string.IsNullOrEmpty(header)
            ? header.ToString()
            : "user:" + subject;
}
