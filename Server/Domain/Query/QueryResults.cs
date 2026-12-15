// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Domain.Query;

/// <summary>
/// The answer to a query tool call.
/// </summary>
/// <remarks>
/// Either the rows themselves or a handle standing for them, never both in full. A result that
/// stays in the server is what keeps an intermediate set of fifty thousand identifiers out of the
/// model context - the model carries the name, the server carries the rows.
/// </remarks>
/// <param name="Columns">The column names, in order.</param>
/// <param name="Rows">
/// The rows, capped at the configured maximum. When a handle was produced this holds a preview
/// rather than the whole set.
/// </param>
/// <param name="RowCount">How many rows the query actually produced, before any capping.</param>
/// <param name="Handle">The handle standing for the full result, when one was produced.</param>
/// <param name="Truncated">Whether <see cref="Rows"/> is shorter than <see cref="RowCount"/>.</param>
/// <param name="AsOf">How current the projection is.</param>
/// <param name="Withheld">
/// How many values the result filter removed. Zero in normal operation: the row level security
/// underneath should already have kept them out. A number other than zero is a bug report, and it
/// is surfaced rather than hidden so that it reads as one.
/// </param>
public sealed record QueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    int RowCount,
    string? Handle,
    bool Truncated,
    DateTimeOffset? AsOf,
    int Withheld);

/// <summary>
/// A server-side result set the model refers to by name.
/// </summary>
/// <param name="Name">The name the model writes, for example <c>A</c>.</param>
/// <param name="TableName">The temporary table holding the rows.</param>
/// <param name="RowCount">How many rows it holds.</param>
/// <param name="CreatedAt">When it was created, for the idle sweep.</param>
public sealed record Handle(
    string Name,
    string TableName,
    int RowCount,
    DateTimeOffset CreatedAt);

/// <summary>
/// One use case the caller may work in.
/// </summary>
/// <param name="Id">The use case GUID.</param>
/// <param name="Name">What it is called, or <c>null</c> while the use case projection does not hold it.</param>
/// <param name="ClassificationCount">How many classifications it lets the caller see.</param>
/// <param name="PropertyCount">How many properties it lets the caller see.</param>
public sealed record UseCaseSummary(
    Guid Id, string? Name, int ClassificationCount, int PropertyCount);
