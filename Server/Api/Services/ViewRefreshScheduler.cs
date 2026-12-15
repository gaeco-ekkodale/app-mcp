// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;

using Gaeco.Mcp.Infrastructure.Repositories;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// Lets the ingest mark the generated views as out of date with the catalogue.
/// </summary>
public interface IViewRefresh
{
    /// <summary>
    /// Records that the catalogue changed; the views are regenerated shortly afterwards, once.
    /// </summary>
    void MarkStale();
}

/// <summary>
/// Regenerates the views once the catalogue has stopped changing for a moment.
/// </summary>
/// <remarks>
/// A guideline arrives as one event per classification - well over a thousand for IFC. Regenerating
/// per event would rebuild the whole set that often, so the events only mark the views stale and
/// this regenerates after <c>quietPeriod</c> without events, or after <c>maxDelay</c> at the latest.
/// <para/>
/// The price is a window of seconds in which <c>describe_schema</c> can name a view or column the
/// database does not have yet. The regeneration at startup covers a crash inside that window.
/// </remarks>
public sealed class ViewRefreshScheduler : BackgroundService, IViewRefresh
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ViewRefreshScheduler> _logger;
    private readonly TimeSpan _quietPeriod;
    private readonly TimeSpan _maxDelay;

    // Released once per transition from fresh to stale, so it never counts above one.
    private readonly SemaphoreSlim _signal = new(0);

    private int _stale;
    private long _lastMarked;

    /// <summary>Creates the scheduler.</summary>
    /// <param name="scopes">For the scope a regeneration runs in.</param>
    /// <param name="logger">Log.</param>
    /// <param name="quietPeriod">How long the catalogue has to stay unchanged. Five seconds by default.</param>
    /// <param name="maxDelay">How long a stale set of views may wait at most. A minute by default.</param>
    public ViewRefreshScheduler(
        IServiceScopeFactory scopes,
        ILogger<ViewRefreshScheduler> logger,
        TimeSpan? quietPeriod = null,
        TimeSpan? maxDelay = null)
    {
        _scopes = scopes;
        _logger = logger;
        _quietPeriod = quietPeriod ?? TimeSpan.FromSeconds(5);
        _maxDelay = maxDelay ?? TimeSpan.FromMinutes(1);
    }

    /// <inheritdoc />
    public void MarkStale()
    {
        Volatile.Write(ref _lastMarked, Stopwatch.GetTimestamp());

        if (Interlocked.Exchange(ref _stale, 1) == 0)
            _signal.Release();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _signal.WaitAsync(stoppingToken);
                await WaitForQuietAsync(Stopwatch.GetTimestamp(), stoppingToken);

                // Cleared before the catalogue is read, not after: a change that lands while the
                // views are being built marks them stale again and gets a run of its own.
                Interlocked.Exchange(ref _stale, 0);

                await RegenerateAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down. The next start regenerates from the catalogue anyway.
        }
    }

    private async Task WaitForQuietAsync(long firstMarked, CancellationToken stoppingToken)
    {
        while (true)
        {
            var sinceLast = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastMarked));
            var sinceFirst = Stopwatch.GetElapsedTime(firstMarked);

            var remaining = TimeSpan.FromTicks(Math.Min(
                (_quietPeriod - sinceLast).Ticks,
                (_maxDelay - sinceFirst).Ticks));

            if (remaining <= TimeSpan.Zero)
                return;

            await Task.Delay(remaining, stoppingToken);
        }
    }

    private async Task RegenerateAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var generator = scope.ServiceProvider.GetRequiredService<IViewGenerator>();

            await generator.RegenerateAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            // Kept stale rather than given up on: the catalogue is right, only the views are
            // behind, and a database having a bad minute comes back.
            _logger.LogError(ex, "Regenerating the views failed; trying again in {Delay}.", RetryDelay);

            await Task.Delay(RetryDelay, stoppingToken);
            MarkStale();
        }
    }
}
