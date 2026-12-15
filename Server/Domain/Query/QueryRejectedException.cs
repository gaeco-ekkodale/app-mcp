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
/// A query that could not be run, phrased so the model can do something about it.
/// </summary>
/// <remarks>
/// The reason this type exists rather than letting the database exception travel: a model that is
/// told "an error occurred" has no move except to try the same thing again. One that is told
/// <c>column "floor_area" does not exist</c> corrects itself on the next turn.
/// <para/>
/// Which is why <see cref="Reason"/> decides how much detail goes out. A statement the caller wrote
/// badly is theirs to see. A refusal by the database is not: the wording of a permission error
/// confirms that the table exists, and confirming a table exists to someone who may not read it is
/// the one thing this service is built not to do.
/// </remarks>
public class QueryRejectedException(QueryRejection reason, string message, string? detail = null)
    : Exception(message)
{
    /// <summary>Why it was rejected.</summary>
    public QueryRejection Reason { get; } = reason;

    /// <summary>What actually happened, for the log. Never sent to the caller.</summary>
    public string? Detail { get; } = detail;
}

/// <summary>Why a query was rejected.</summary>
public enum QueryRejection
{
    /// <summary>The statement is wrong - a typo, an unknown column, a type that does not compare.</summary>
    BadStatement,

    /// <summary>The database refused it. The caller learns that, and nothing more.</summary>
    NotPermitted,

    /// <summary>It ran past the statement timeout.</summary>
    TooSlow,

    /// <summary>Something else went wrong. Logged in full, reported as little.</summary>
    Internal
}
