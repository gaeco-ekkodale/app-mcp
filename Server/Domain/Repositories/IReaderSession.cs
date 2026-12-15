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

namespace Gaeco.Mcp.Domain.Repositories;

/// <summary>
/// One conversation's pinned connection to Postgres, as the reader login.
/// </summary>
/// <remarks>
/// Pinned because of handles. A temporary table belongs to the connection that created it, so a
/// session that wants to hand an intermediate result from one tool call to the next has to keep
/// the same connection between them.
/// <para/>
/// Every statement runs in a transaction that first sets the caller and the lens as session
/// variables. Those come from the token and the session, never from the query text.
/// </remarks>
public interface IReaderSession : IAsyncDisposable
{
    /// <summary>The handles currently open, keyed by the name the model writes.</summary>
    IReadOnlyDictionary<string, Handle> Handles { get; }

    /// <summary>When this session was last used, for the idle sweep.</summary>
    DateTimeOffset LastUsedAt { get; }

    /// <summary>
    /// Whether a statement is running on this session right now.
    /// </summary>
    /// <remarks>
    /// Read by the store when it is full and has to close somebody's session: a conversation that
    /// is merely quiet loses its handles, one that is mid-query is never cut off underneath the
    /// statement.
    /// </remarks>
    bool IsBusy { get; }

    /// <summary>
    /// Runs a read and returns the rows.
    /// </summary>
    /// <param name="caller">Who is asking and through which lens.</param>
    /// <param name="sql">The statement, with its <c>$A</c> placeholders already resolved.</param>
    /// <param name="maxRows">How many rows to return at most.</param>
    /// <param name="parameters">
    /// Values for the <c>@name</c> parameters of a server-built statement. A statement the model
    /// wrote has none.
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<(IReadOnlyList<string> Columns, List<IReadOnlyList<object?>> Rows, bool Truncated)> QueryAsync(
        CallerContext caller,
        string sql,
        int maxRows,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a read into a handle, and returns the handle together with a short preview.
    /// </summary>
    /// <param name="caller">Who is asking and through which lens.</param>
    /// <param name="sql">The statement, with its placeholders already resolved.</param>
    /// <param name="handleName">The name the model will refer to the result by.</param>
    /// <param name="previewRows">How many rows the preview shows.</param>
    /// <param name="parameters">
    /// Values for the <c>@name</c> parameters of a server-built statement. A statement the model
    /// wrote has none.
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<(Handle Handle, IReadOnlyList<string> Columns, List<IReadOnlyList<object?>> Preview)> QueryIntoHandleAsync(
        CallerContext caller,
        string sql,
        string handleName,
        int previewRows,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the identifiers held by a handle, to hand them to the graph store.</summary>
    /// <param name="handle">The handle.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<Guid>> ReadHandleIdsAsync(Handle handle, CancellationToken cancellationToken = default);
}

/// <summary>Hands out the pinned connection belonging to a conversation, and sweeps idle ones.</summary>
public interface IReaderSessionStore
{
    /// <summary>The session for this conversation, opening one if this is the first call.</summary>
    /// <param name="sessionId">The MCP session.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReaderSession> GetOrCreateAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Closes a session and drops its handles.</summary>
    /// <param name="sessionId">The MCP session.</param>
    Task ReleaseAsync(string sessionId);

    /// <summary>Closes every session that has sat idle longer than the configured limit.</summary>
    /// <param name="idleFor">How long counts as idle.</param>
    Task SweepAsync(TimeSpan idleFor);
}
