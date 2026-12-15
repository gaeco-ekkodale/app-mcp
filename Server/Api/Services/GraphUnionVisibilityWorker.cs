// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Threading.Channels;

using Gaeco.Graph.Projection;

using Gaeco.Mcp.Infrastructure;

namespace Gaeco.Mcp.Api.Services;

/// <summary>Runs <see cref="GraphUnionVisibility"/> whenever the graph projection's progress changed.</summary>
public sealed class GraphUnionVisibilityWorker(
    IGraphProjectionProgress progress,
    GraphUnionVisibility visibility,
    ILogger<GraphUnionVisibilityWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        progress.Changed += OnChanged;

        try
        {
            _signal.Writer.TryWrite(true);

            while (await _signal.Reader.WaitToReadAsync(stoppingToken))
            {
                _signal.Reader.TryRead(out _);

                try
                {
                    await visibility.ReconcileAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Bringing the graph union in line with the assigned use cases failed; trying again.");
                    await Task.Delay(RetryDelay, stoppingToken);
                    _signal.Writer.TryWrite(true);
                }
            }
        }
        finally
        {
            progress.Changed -= OnChanged;
        }
    }

    private void OnChanged(object? sender, EventArgs e) => _signal.Writer.TryWrite(true);
}
