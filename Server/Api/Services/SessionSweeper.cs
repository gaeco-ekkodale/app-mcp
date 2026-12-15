// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.Extensions.Options;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// Closes conversations nobody came back to.
/// </summary>
/// <remarks>
/// Each conversation pins a database connection for as long as its handles live, and MCP has no
/// reliable "goodbye" - a client that closes its laptop lid simply stops sending. Without this the
/// connection count would only ever grow.
/// </remarks>
public class SessionSweeper(
    IReaderSessionStore sessions,
    IOptions<QueryOptions> queryOptions,
    ILogger<SessionSweeper> logger) : BackgroundService
{
    private readonly QueryOptions _query = queryOptions.Value;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idleLimit = TimeSpan.FromMinutes(_query.SessionIdleMinutes);
        var interval = TimeSpan.FromMinutes(Math.Max(1, _query.SessionIdleMinutes / 5.0));

        logger.LogInformation(
            "Sweeping reader sessions idle for more than {Idle}, every {Interval}.", idleLimit, interval);

        using var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await sessions.SweepAsync(idleLimit);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sweeping reader sessions failed; will try again.");
            }
        }
    }
}
