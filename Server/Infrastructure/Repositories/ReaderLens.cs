// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Npgsql;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <summary>
/// Writes the lens of a reader connection: the use case and user groups the row level security
/// policies decide by.
/// </summary>
/// <remarks>
/// The lens is a row in <c>reader_lens</c> keyed by the backend pid of the reader connection, written
/// as the owner. <c>mcp_reader</c> has no grant on the table and reads its own row only through
/// <c>current_use_case()</c> and <c>current_groups()</c>, so a statement running as the reader cannot
/// change the lens it runs under.
/// </remarks>
public static class ReaderLens
{
    /// <summary>The backend pid of a reader connection, which keys its lens.</summary>
    /// <param name="reader">An open reader connection.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task<int> BackendPidAsync(NpgsqlConnection reader, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", reader);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Sets the lens of a reader connection. It applies to every statement after this.</summary>
    /// <param name="ownerConnectionString">The owner connection string.</param>
    /// <param name="pid">The backend pid of the reader connection.</param>
    /// <param name="useCaseId">The use case, or <c>null</c> for none: nothing is visible then.</param>
    /// <param name="userGroupIds">The caller's user groups.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task WriteAsync(
        string ownerConnectionString,
        int pid,
        Guid? useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO reader_lens (pid, use_case_id, user_group_ids, written_at)
            VALUES (@pid, @useCase, @groups, now())
            ON CONFLICT (pid) DO UPDATE
              SET use_case_id    = excluded.use_case_id,
                  user_group_ids = excluded.user_group_ids,
                  written_at     = excluded.written_at
            """, connection);

        command.Parameters.AddWithValue("pid", pid);
        command.Parameters.AddWithValue("useCase", (object?)useCaseId ?? DBNull.Value);
        command.Parameters.AddWithValue("groups", userGroupIds.ToArray());

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Removes the lens of a pid, and those of backends that no longer exist.
    /// </summary>
    /// <remarks>
    /// A pid is reused once its backend has gone. Run when a reader connection opens and when it
    /// closes, so a new connection never starts with a lens left behind by an earlier one.
    /// </remarks>
    /// <param name="ownerConnectionString">The owner connection string.</param>
    /// <param name="pid">The backend pid of the reader connection.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task RemoveAsync(
        string ownerConnectionString, int pid, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            DELETE FROM reader_lens l
             WHERE l.pid = @pid
                OR NOT EXISTS (SELECT 1 FROM pg_stat_activity a WHERE a.pid = l.pid)
            """, connection);

        command.Parameters.AddWithValue("pid", pid);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
