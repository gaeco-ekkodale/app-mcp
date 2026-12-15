// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;

namespace Gaeco.Mcp.Infrastructure.Options;

/// <summary>
/// What a query is allowed to cost.
/// </summary>
/// <remarks>
/// These are not tuning knobs so much as a promise to the rest of the system: a model writing an
/// unbounded query gets an error, not an outage.
/// </remarks>
public class QueryOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Query";

    /// <summary>How long a single statement may run.</summary>
    [Range(1, 300)]
    public int StatementTimeoutSeconds { get; set; } = 5;

    /// <summary>How many rows a tool may return to the model.</summary>
    [Range(1, 10000)]
    public int MaxRows { get; set; } = 500;

    /// <summary>How many rows a preview shows when the result went into a handle instead.</summary>
    [Range(0, 100)]
    public int PreviewRows { get; set; } = 5;

    /// <summary>How many handles one session may hold open.</summary>
    [Range(1, 100)]
    public int MaxHandlesPerSession { get; set; } = 10;

    /// <summary>How many rows one handle may hold.</summary>
    [Range(1, 10_000_000)]
    public int MaxHandleRows { get; set; } = 100_000;

    /// <summary>How long a session may sit idle before its connection and handles are dropped.</summary>
    [Range(1, 1440)]
    public int SessionIdleMinutes { get; set; } = 30;

    /// <summary>
    /// How many conversations may hold a reader connection at once.
    /// </summary>
    /// <remarks>
    /// Every conversation pins one Postgres connection for as long as its handles live, and
    /// Postgres has a hard ceiling on connections. Without this cap the first symptom of too many
    /// people is Postgres refusing connections to everyone, including the ingest. With it, the
    /// oldest idle conversation loses its handles instead - an inconvenience for one person rather
    /// than an outage for all of them. Size it below max_connections with room for the ingest and
    /// the schema queries.
    /// </remarks>
    [Range(1, 1000)]
    public int MaxSessions { get; set; } = 50;
}
