// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Keeps the graph union (<see cref="GraphUnion"/>) to the assigned use cases when that set changes.
/// </summary>
/// <remarks>
/// The projection calls no handler when a use case is hidden or visible again: a hidden one only
/// leaves the assigned use cases and keeps its rows, and one visible again is read on with only its
/// net changes. So every node and relation of such a use case is computed again here, in blocks of
/// <see cref="BlockSize"/>, each in a transaction of its own. <c>union_use_case</c> holds the use
/// cases the union was brought in line with, so a restart does this only for what changed meanwhile.
/// Between changes of the set it reads nothing.
/// </remarks>
public sealed class GraphUnionVisibility(
    IServiceScopeFactory scopeFactory,
    IAssignedUseCases assigned,
    ILogger<GraphUnionVisibility> logger)
{
    private const int BlockSize = 1000;

    private readonly SemaphoreSlim _gate = new(1, 1);

    private HashSet<Guid>? _held;

    /// <summary>
    /// Takes what hidden use cases contributed out of the union and adds what use cases assigned or
    /// visible again hold. Does nothing until the assigned use cases are listed.
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task ReconcileAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            var current = assigned.Current;

            if (!current.Listed)
                return;

            _held ??= await LoadAsync(cancellationToken);

            foreach (var hidden in _held.Where(u => !current.UseCases.Contains(u)).ToList())
            {
                var (nodes, relations) = await RecomputeAsync(hidden, current.UseCases, cancellationToken);
                await ForgetAsync(hidden, cancellationToken);
                _held.Remove(hidden);

                logger.LogInformation(
                    "Use case {UseCaseId} is hidden; its {Nodes} nodes and {Relations} relations were taken out of the graph union.",
                    hidden, nodes, relations);
            }

            foreach (var shown in current.UseCases.Where(u => !_held.Contains(u)).ToList())
            {
                var (nodes, relations) = await RecomputeAsync(shown, current.UseCases, cancellationToken);
                await RememberAsync(shown, cancellationToken);
                _held.Add(shown);

                logger.LogInformation(
                    "Use case {UseCaseId} is assigned; its {Nodes} nodes and {Relations} relations are in the graph union.",
                    shown, nodes, relations);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HashSet<Guid>> LoadAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

        return [.. await context.UnionUseCases.AsNoTracking().Select(u => u.UseCaseId).ToListAsync(cancellationToken)];
    }

    /// <summary>Computes every node and relation the use case holds again from the given use cases.</summary>
    private async Task<(int Nodes, int Relations)> RecomputeAsync(
        Guid useCaseId, IReadOnlySet<Guid> useCases, CancellationToken cancellationToken)
    {
        var visible = useCases.ToArray();
        var nodes = 0;
        var lastNode = string.Empty;

        while (true)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

            var keys = await context.Database
                .SqlQuery<string>(
                    $"""
                     SELECT node_id AS "Value"
                       FROM graph_node
                      WHERE use_case_id = {useCaseId} AND node_id > {lastNode}
                      ORDER BY node_id
                      LIMIT {BlockSize}
                     """)
                .ToListAsync(cancellationToken);

            if (keys.Count == 0)
                break;

            await SyncAsync(scope, useCaseId, keys, [], visible, cancellationToken);
            nodes += keys.Count;
            lastNode = keys[^1];
        }

        var relations = 0;
        var last = new RelationKey(string.Empty, string.Empty, string.Empty);

        while (true)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

            var rows = await context.Database
                .SqlQuery<RelationRow>(
                    $"""
                     SELECT subject AS "Subject", predicate AS "Predicate", object AS "Object"
                       FROM graph_relation
                      WHERE use_case_id = {useCaseId}
                        AND (subject, predicate, object) > ({last.Subject}, {last.Predicate}, {last.Object})
                      ORDER BY subject, predicate, object
                      LIMIT {BlockSize}
                     """)
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
                break;

            var keys = rows.Select(r => new RelationKey(r.Subject, r.Predicate, r.Object)).ToList();
            await SyncAsync(scope, useCaseId, [], keys, visible, cancellationToken);
            relations += keys.Count;
            last = keys[^1];
        }

        return (nodes, relations);
    }

    private static async Task SyncAsync(
        AsyncServiceScope scope,
        Guid useCaseId,
        IReadOnlyCollection<string> nodeKeys,
        IReadOnlyCollection<RelationKey> relations,
        IReadOnlyCollection<Guid> useCases,
        CancellationToken cancellationToken)
    {
        var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<GraphUnion>()
            .SyncAsync(useCaseId, nodeKeys, relations, useCases, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ForgetAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

        await context.UnionUseCases.Where(u => u.UseCaseId == useCaseId).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task RememberAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO union_use_case (use_case_id) VALUES ({useCaseId}) ON CONFLICT DO NOTHING",
            cancellationToken);
    }

    private sealed class RelationRow
    {
        public string Subject { get; init; } = string.Empty;

        public string Predicate { get; init; } = string.Empty;

        public string Object { get; init; } = string.Empty;
    }
}
