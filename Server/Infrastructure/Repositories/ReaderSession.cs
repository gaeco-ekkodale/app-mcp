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
using System.Globalization;

using Gaeco.Mcp.Domain;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <inheritdoc />
public sealed class ReaderSession : IReaderSession
{
    private readonly NpgsqlConnection _connection;
    private readonly string _ownerConnectionString;
    private readonly int _pid;
    private readonly QueryOptions _query;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Handle> _handles = new(StringComparer.Ordinal);

    private ReaderSession(
        NpgsqlConnection connection, string ownerConnectionString, int pid, QueryOptions query)
    {
        _connection = connection;
        _ownerConnectionString = ownerConnectionString;
        _pid = pid;
        _query = query;
        LastUsedAt = DateTimeOffset.UtcNow;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, Handle> Handles => _handles;

    /// <inheritdoc />
    public DateTimeOffset LastUsedAt { get; private set; }

    /// <inheritdoc />
    public bool IsBusy => _gate.CurrentCount == 0;

    /// <summary>Opens a connection as the reader login.</summary>
    /// <param name="connectionString">The reader connection string.</param>
    /// <param name="ownerConnectionString">The owner connection string, which writes the lens.</param>
    /// <param name="query">The query limits.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task<ReaderSession> OpenAsync(
        string connectionString,
        string ownerConnectionString,
        QueryOptions query,
        CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(connectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);

            var pid = await ReaderLens.BackendPidAsync(connection, cancellationToken);
            await ReaderLens.RemoveAsync(ownerConnectionString, pid, cancellationToken);

            return new ReaderSession(connection, ownerConnectionString, pid, query);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<string> Columns, List<IReadOnlyList<object?>> Rows, bool Truncated)> QueryAsync(
        CallerContext caller,
        string sql,
        int maxRows,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await WriteLensAsync(caller, cancellationToken);

            await using var transaction = await _connection.BeginTransactionAsync(cancellationToken);
            await ApplyTimeoutAsync(transaction, cancellationToken);

            await using var command = new NpgsqlCommand(sql, _connection, transaction);
            AddParameters(command, parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var columns = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                columns[i] = reader.GetName(i);

            var rows = new List<IReadOnlyList<object?>>();
            var truncated = false;

            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count >= maxRows)
                {
                    truncated = true;
                    break;
                }

                var values = new object?[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++)
                    values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);

                rows.Add(values);
            }

            await reader.CloseAsync();
            await transaction.CommitAsync(cancellationToken);

            LastUsedAt = DateTimeOffset.UtcNow;
            return (columns, rows, truncated);
        }
        catch (PostgresException exception)
        {
            throw Translate(exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<(Handle Handle, IReadOnlyList<string> Columns, List<IReadOnlyList<object?>> Preview)>
        QueryIntoHandleAsync(
            CallerContext caller,
            string sql,
            string handleName,
            int previewRows,
            IReadOnlyDictionary<string, object?>? parameters = null,
            CancellationToken cancellationToken = default)
    {
        EnsureHandleAllowed(handleName);

        var tableName = TableNameFor(handleName);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await WriteLensAsync(caller, cancellationToken);

            await using (var transaction = await _connection.BeginTransactionAsync(cancellationToken))
            {
                await ApplyTimeoutAsync(transaction, cancellationToken);

                // ON COMMIT PRESERVE ROWS is the whole point: the table has to outlive the
                // transaction that filled it, because the next tool call is a different one.
                //
                // The row cap is enforced inside the query rather than checked afterwards. A
                // traversal that would have produced a million identifiers should cost one limited
                // scan, not a million rows written to a temporary table and then thrown away.
                var create =
                    $"CREATE TEMP TABLE {tableName} ON COMMIT PRESERVE ROWS AS " +
                    $"SELECT * FROM ({sql}) AS handle_source LIMIT {_query.MaxHandleRows}";

                await using (var drop = new NpgsqlCommand(
                    $"DROP TABLE IF EXISTS {tableName}", _connection, transaction))
                {
                    await drop.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var command = new NpgsqlCommand(create, _connection, transaction))
                {
                    AddParameters(command, parameters);
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }

            var count = await ScalarIntAsync($"SELECT count(*) FROM {tableName}", cancellationToken);

            var (columns, preview, _) = await ReadWithoutLockAsync(
                $"SELECT * FROM {tableName} LIMIT {previewRows}", previewRows, cancellationToken);

            var handle = new Handle(handleName, tableName, count, DateTimeOffset.UtcNow);
            _handles[handleName] = handle;

            LastUsedAt = DateTimeOffset.UtcNow;
            return (handle, columns, preview);
        }
        catch (PostgresException exception)
        {
            throw Translate(exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ReadHandleIdsAsync(
        Handle handle, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var ids = new List<Guid>(handle.RowCount);

            await using var command = new NpgsqlCommand(
                $"SELECT * FROM {handle.TableName}", _connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0) && reader.GetFieldType(0) == typeof(Guid))
                    ids.Add(reader.GetGuid(0));
            }

            LastUsedAt = DateTimeOffset.UtcNow;
            return ids;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // The lens goes before the connection: once the backend has gone, its pid may already belong
        // to a new session with a lens of its own. A lens left behind by a failure here is removed
        // when a connection with that pid opens. The temporary tables go with the connection.
        try
        {
            await ReaderLens.RemoveAsync(_ownerConnectionString, _pid, CancellationToken.None);
        }
        catch (NpgsqlException)
        {
        }

        await _connection.DisposeAsync();
        _gate.Dispose();
    }

    /// <summary>
    /// Tells Postgres who is asking, before every call.
    /// </summary>
    /// <remarks>
    /// Written as the owner into <c>reader_lens</c> rather than set as a session variable on the
    /// reader connection: every role may call <c>set_config</c>, so a variable could be changed by
    /// the statement it is meant to restrict. The lens stays on the connection until the next call
    /// writes its own; between calls the connection reads only its temporary tables.
    /// </remarks>
    private Task WriteLensAsync(CallerContext caller, CancellationToken cancellationToken) =>
        ReaderLens.WriteAsync(
            _ownerConnectionString, _pid, caller.UseCaseId, caller.UserGroupIds, cancellationToken);

    /// <summary>
    /// Puts a ceiling on what the statement may cost, for this transaction only.
    /// </summary>
    private async Task ApplyTimeoutAsync(NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT set_config('statement_timeout', @timeout, true)", _connection, transaction);

        command.Parameters.AddWithValue("timeout",
            (_query.StatementTimeoutSeconds * 1000).ToString(CultureInfo.InvariantCulture));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Attaches the values of a server-built statement.
    /// </summary>
    /// <remarks>
    /// Only the traversal uses this today. A statement the model wrote carries no parameters -
    /// everything it refers to is either literal text or a resolved handle table.
    /// </remarks>
    private static void AddParameters(
        NpgsqlCommand command, IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null)
            return;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private async Task<int> ScalarIntAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, _connection);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private async Task<(IReadOnlyList<string> Columns, List<IReadOnlyList<object?>> Rows, bool Truncated)>
        ReadWithoutLockAsync(string sql, int maxRows, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, _connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var columns = new string[reader.FieldCount];
        for (var i = 0; i < reader.FieldCount; i++)
            columns[i] = reader.GetName(i);

        var rows = new List<IReadOnlyList<object?>>();
        while (rows.Count < maxRows && await reader.ReadAsync(cancellationToken))
        {
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);

            rows.Add(values);
        }

        return (columns, rows, false);
    }

    private void EnsureHandleAllowed(string handleName)
    {
        if (!HandleReference.IsValidName(handleName))
            throw new ArgumentException(
                $"'{handleName}' is not a usable name for a result set: letters and digits only.",
                nameof(handleName));

        if (!_handles.ContainsKey(handleName) && _handles.Count >= _query.MaxHandlesPerSession)
            throw new InvalidOperationException(
                $"This conversation already holds {_handles.Count} result sets, which is the limit. " +
                "Reuse one of them instead of opening another.");
    }

    /// <summary>
    /// The table behind a handle. Lower-cased and prefixed, because the name comes from the model
    /// and the validation above has already restricted it to letters and digits.
    /// </summary>
    private static string TableNameFor(string handleName) =>
        "h_" + handleName.ToLowerInvariant();

    /// <summary>
    /// Turns a Postgres error into something the model can act on - or into a refusal that says
    /// nothing.
    /// </summary>
    /// <remarks>
    /// The split is the point. A statement the caller wrote badly is theirs to see: an unknown
    /// column, a type that does not compare, a syntax error. Everything else is reported as a flat
    /// refusal and logged in full, because the wording of a permission error confirms that a table
    /// exists - and confirming existence to someone who may not read it is exactly the leak this
    /// service is built to prevent.
    /// </remarks>
    internal static QueryRejectedException Translate(PostgresException exception) => exception.SqlState switch
    {
        // The caller's own statement.
        PostgresErrorCodes.SyntaxError
            or PostgresErrorCodes.UndefinedColumn
            or PostgresErrorCodes.UndefinedTable
            or PostgresErrorCodes.UndefinedFunction
            or PostgresErrorCodes.UndefinedParameter
            or PostgresErrorCodes.DatatypeMismatch
            or PostgresErrorCodes.InvalidTextRepresentation
            or PostgresErrorCodes.AmbiguousColumn
            or PostgresErrorCodes.GroupingError
            or PostgresErrorCodes.DivisionByZero =>
            new QueryRejectedException(QueryRejection.BadStatement, exception.MessageText, exception.ToString()),

        PostgresErrorCodes.QueryCanceled =>
            new QueryRejectedException(
                QueryRejection.TooSlow,
                "The query ran past the time limit. Narrow it down - filter earlier, or keep the " +
                "intermediate result in a handle and work from there.",
                exception.ToString()),

        PostgresErrorCodes.InsufficientPrivilege
            or PostgresErrorCodes.ReadOnlySqlTransaction =>
            new QueryRejectedException(
                QueryRejection.NotPermitted,
                "The query was refused. This server only reads, and only what describe_schema " +
                "lists for you.",
                exception.ToString()),

        _ => new QueryRejectedException(
            QueryRejection.Internal,
            "The query could not be run.",
            exception.ToString())
    };
}

/// <inheritdoc />
public sealed class ReaderSessionStore(
    IOptions<PostgresOptions> postgresOptions,
    IOptions<QueryOptions> queryOptions,
    ILogger<ReaderSessionStore> logger) : IReaderSessionStore
{
    private readonly PostgresOptions _postgres = postgresOptions.Value;
    private readonly QueryOptions _query = queryOptions.Value;
    private readonly ConcurrentDictionary<string, ReaderSession> _sessions = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<IReaderSession> GetOrCreateAsync(
        string sessionId, CancellationToken cancellationToken = default)
    {
        if (_sessions.TryGetValue(sessionId, out var existing))
            return existing;

        await MakeRoomAsync(sessionId);

        var opened = await ReaderSession.OpenAsync(
            _postgres.ReaderConnectionString, _postgres.OwnerConnectionString, _query, cancellationToken);

        if (_sessions.TryAdd(sessionId, opened))
        {
            logger.LogDebug("Opened reader session {SessionId}.", sessionId);
            return opened;
        }

        // Another request for the same conversation won the race; the loser closes its connection.
        await opened.DisposeAsync();
        return _sessions[sessionId];
    }

    /// <summary>
    /// Frees a slot when every one of them is taken.
    /// </summary>
    /// <remarks>
    /// The conversation that has been quiet longest gives up its connection and its handles; the
    /// person can carry on, they just cannot refer to results they parked. A session that is
    /// running a statement right now is never the one closed - cutting a connection under an
    /// executing query turns one person's full house into another person's broken answer.
    /// <para/>
    /// When every session is mid-query the new conversation is refused with a sentence that says
    /// so. That is the honest outcome at genuine capacity, and it is also the log line that tells
    /// operations to raise <c>Query:MaxSessions</c>.
    /// <para/>
    /// The count check races against other creators, so a burst can briefly overshoot the cap by
    /// the width of the burst. That is accepted: the cap protects the connection budget, and a
    /// margin belongs in that budget anyway.
    /// </remarks>
    private async Task MakeRoomAsync(string sessionId)
    {
        while (_sessions.Count >= _query.MaxSessions)
        {
            var idlest = _sessions
                .Where(kv => !kv.Value.IsBusy)
                .OrderBy(kv => kv.Value.LastUsedAt)
                .Select(kv => kv.Key)
                .FirstOrDefault();

            if (idlest is null)
            {
                throw new InvalidOperationException(
                    $"This server is at its limit of {_query.MaxSessions} concurrent conversations "
                    + "and every one of them is running a query. Try again in a moment.");
            }

            logger.LogWarning(
                "All {Max} reader sessions are taken; closing the idlest ({Idlest}) to make room "
                + "for {SessionId}. Its handles are gone. If this happens often, raise Query:MaxSessions.",
                _query.MaxSessions, idlest, sessionId);

            await ReleaseAsync(idlest);
        }
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out var session))
            return;

        await session.DisposeAsync();
        logger.LogDebug("Closed reader session {SessionId}.", sessionId);
    }

    /// <inheritdoc />
    public async Task SweepAsync(TimeSpan idleFor)
    {
        var cutoff = DateTimeOffset.UtcNow - idleFor;

        foreach (var (id, session) in _sessions.ToArray())
        {
            if (session.LastUsedAt > cutoff)
                continue;

            await ReleaseAsync(id);
            logger.LogInformation("Swept reader session {SessionId} after {Idle} idle.", id, idleFor);
        }
    }
}
