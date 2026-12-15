// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Domain.Schema;
using Gaeco.Mcp.Infrastructure;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.Extensions.Options;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// What the two query tools actually do, once the protocol is peeled away.
/// </summary>
public interface IQueryService
{
    /// <summary>The use cases assigned to this service that this caller has rights in.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<UseCaseSummary>> ListUseCasesAsync(
        CallerContext caller, CancellationToken cancellationToken = default);

    /// <summary>The vocabulary of the chosen use case, reduced to this caller.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="views">The views whose columns to list. Empty returns the index alone.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<SchemaDescription> DescribeSchemaAsync(
        CallerContext caller,
        IReadOnlyList<string> views,
        CancellationToken cancellationToken = default);

    /// <summary>Runs a read against the views.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="sql">The statement as the model wrote it, placeholders included.</param>
    /// <param name="into">The handle to keep the result in, or <c>null</c> to return the rows.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<QueryResult> QueryPropertiesAsync(
        CallerContext caller, string sql, string? into, CancellationToken cancellationToken = default);

    /// <summary>Runs a traversal against the topology.</summary>
    /// <param name="caller">The caller.</param>
    /// <param name="cypher">The traversal as the model wrote it.</param>
    /// <param name="inputs">The handles whose identifiers it refers to.</param>
    /// <param name="into">The handle to keep the identifiers in, or <c>null</c> to return them.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<QueryResult> QueryGraphAsync(
        CallerContext caller,
        string cypher,
        IReadOnlyList<string> inputs,
        string? into,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class QueryService(
    ISchemaQueries schemaQueries,
    IReaderSessionStore sessions,
    IGraphStore graphStore,
    IResultFilter resultFilter,
    IAssignedUseCases assignedUseCases,
    IOptions<QueryOptions> queryOptions,
    ILogger<QueryService> logger) : IQueryService
{
    private readonly QueryOptions _query = queryOptions.Value;

    /// <inheritdoc />
    public async Task<IReadOnlyList<UseCaseSummary>> ListUseCasesAsync(
        CallerContext caller, CancellationToken cancellationToken = default)
    {
        var assigned = assignedUseCases.Current.UseCases;
        var withRights = await schemaQueries.GetUseCasesAsync(caller.UserGroupIds, cancellationToken);

        return [.. withRights.Where(u => assigned.Contains(u.Id))];
    }

    /// <inheritdoc />
    public Task<SchemaDescription> DescribeSchemaAsync(
        CallerContext caller,
        IReadOnlyList<string> views,
        CancellationToken cancellationToken = default)
    {
        var useCaseId = RequireUseCase(caller);
        return schemaQueries.DescribeAsync(useCaseId, caller.UserGroupIds, views, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<QueryResult> QueryPropertiesAsync(
        CallerContext caller, string sql, string? into, CancellationToken cancellationToken = default)
    {
        RequireUseCase(caller);

        if (!StatementGuard.IsSingleRead(sql, out var guardError))
            throw new ArgumentException(guardError, nameof(sql));

        var session = await sessions.GetOrCreateAsync(caller.SessionId, cancellationToken);

        if (!HandleReference.TryResolve(sql, session.Handles, out var resolved, out var handleError))
            throw new ArgumentException(handleError, nameof(sql));

        var asOf = await schemaQueries.GetAsOfAsync(cancellationToken);

        if (into is not null)
        {
            var (handle, handleColumns, preview) = await session.QueryIntoHandleAsync(
                caller, resolved, into, _query.PreviewRows, cancellationToken: cancellationToken);

            logger.LogInformation(
                "Session {Session} kept {Rows} rows as ${Handle}.", caller.SessionId, handle.RowCount, into);

            return new QueryResult(
                handleColumns, preview, handle.RowCount, handle.Name,
                Truncated: handle.RowCount > preview.Count, asOf, Withheld: 0);
        }

        var (columns, rows, truncated) = await session.QueryAsync(
            caller, resolved, _query.MaxRows, cancellationToken: cancellationToken);

        // The column names only. This runs on every query, and building the whole description to
        // get at them made each one pay for the schema.
        var vocabulary = await schemaQueries.GetReadableColumnsAsync(
            caller.UseCaseId!.Value, caller.UserGroupIds, cancellationToken);

        var withheld = resultFilter.Apply(vocabulary, caller.UseCaseId!.Value, columns, rows);

        return new QueryResult(columns, rows, rows.Count, Handle: null, truncated, asOf, withheld);
    }

    /// <inheritdoc />
    public async Task<QueryResult> QueryGraphAsync(
        CallerContext caller,
        string cypher,
        IReadOnlyList<string> inputs,
        string? into,
        CancellationToken cancellationToken = default)
    {
        var useCaseId = RequireUseCase(caller);

        var session = await sessions.GetOrCreateAsync(caller.SessionId, cancellationToken);
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);

        // The identifiers come out of the handles here, in the server, and go into the traversal as
        // parameters. They never pass through the model - which is the entire reason handles exist,
        // and also why a step of fifty thousand identifiers costs nothing in context.
        //
        // A handle only ever holds identifiers of rows that were visible when it was filled, so a
        // traversal starting from one cannot reach further than the query that produced it.
        foreach (var name in inputs)
        {
            if (!session.Handles.TryGetValue(name, out var handle))
                throw new ArgumentException(
                    $"Unknown result set ${name}. " + OpenHandles(session), nameof(inputs));

            var ids = await session.ReadHandleIdsAsync(handle, cancellationToken);
            parameters[name] = ids.Select(id => id.ToString()).ToArray();
        }

        // The same classifications the node policy lets through: the traversal neither passes
        // through nor filters on a node the caller may not see.
        var visible = await schemaQueries.GetVisibleClassificationsAsync(
            useCaseId, caller.UserGroupIds, cancellationToken);

        var found = await graphStore.TraverseAsync(
            cypher, parameters, visible, _query.MaxHandleRows, cancellationToken);

        var asOf = await schemaQueries.GetAsOfAsync(cancellationToken);

        // The ids are pushed back through the node table under the caller's lens before they become
        // a result, so the policies decide here as everywhere else: an id the traversal returned
        // that is not a visible node (a literal, a node hidden since) drops out. What survives
        // carries its classification and name, which the caller could read anyway - it saves the
        // round trip that resolving bare ids always cost.
        const string resolve =
            "SELECT n.id, n.classification_identifier AS classification, n.name " +
            "  FROM node n WHERE n.id = ANY(@found) ORDER BY n.name NULLS LAST, n.id";

        var resolveParameters = new Dictionary<string, object?>
        {
            ["found"] = found.ToArray()
        };

        if (into is not null)
        {
            var (handle, columns, preview) = await session.QueryIntoHandleAsync(
                caller, resolve, into, _query.PreviewRows, resolveParameters, cancellationToken);

            logger.LogInformation(
                "Session {Session} traversed to {Rows} visible nodes, kept as ${Handle}.",
                caller.SessionId, handle.RowCount, into);

            return new QueryResult(
                columns, preview, handle.RowCount, handle.Name,
                Truncated: handle.RowCount > preview.Count, asOf, Withheld: 0);
        }

        var (resultColumns, rows, truncated) = await session.QueryAsync(
            caller, resolve, _query.MaxRows, resolveParameters, cancellationToken);

        return new QueryResult(
            resultColumns, rows, rows.Count, Handle: null, truncated, asOf, Withheld: 0);
    }

    /// <summary>
    /// Insists that a lens has been chosen and is still assigned to this service.
    /// </summary>
    /// <remarks>
    /// Checked here as well as in the database. Postgres would answer an unset lens with an empty
    /// result, which is safe but tells the model nothing it can act on; this says what to do about
    /// it. The assignment is checked on every call, because the admin may withdraw a use case
    /// during a conversation.
    /// </remarks>
    private Guid RequireUseCase(CallerContext caller)
    {
        var useCaseId = caller.UseCaseId
            ?? throw new InvalidOperationException(
                "No use case has been chosen for this conversation. Call list_use_cases first and " +
                "choose one - it decides what is visible.");

        var refusal = assignedUseCases.Current.Refusal(useCaseId);
        if (refusal is not null)
            throw new InvalidOperationException(refusal);

        return useCaseId;
    }

    private static string OpenHandles(IReaderSession session) =>
        session.Handles.Count == 0
            ? "None are open in this conversation."
            : "Open: " + string.Join(", ", session.Handles.Keys.Order().Select(k => "$" + k));
}
