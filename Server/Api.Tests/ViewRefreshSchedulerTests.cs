// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// A burst of guideline events regenerates the views once, after it has ended.
/// </summary>
public class ViewRefreshSchedulerTests
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    private readonly IViewGenerator _generator = Substitute.For<IViewGenerator>();

    private ViewRefreshScheduler Scheduler(TimeSpan maxDelay)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _generator);

        return new ViewRefreshScheduler(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ViewRefreshScheduler>.Instance,
            Quiet,
            maxDelay);
    }

    private async Task<int> RegenerationsAsync()
    {
        await Task.Yield();
        return _generator.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IViewGenerator.RegenerateAsync));
    }

    [Fact]
    public async Task A_burst_regenerates_once_after_it_has_ended()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var scheduler = Scheduler(TimeSpan.FromMinutes(1));
        await scheduler.StartAsync(cancel);

        for (var i = 0; i < 5; i++)
        {
            scheduler.MarkStale();
            await Task.Delay(Quiet / 3, cancel);
        }

        (await RegenerationsAsync()).ShouldBe(0, "the catalogue was still changing");

        await Task.Delay(Quiet * 4, cancel);
        (await RegenerationsAsync()).ShouldBe(1);

        scheduler.MarkStale();
        await Task.Delay(Quiet * 4, cancel);
        (await RegenerationsAsync()).ShouldBe(2, "a later change gets a run of its own");

        await scheduler.StopAsync(cancel);
    }

    /// <summary>A long upload does not keep the views stale until its very end.</summary>
    [Fact]
    public async Task An_endless_stream_still_regenerates_after_the_maximum_delay()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var scheduler = Scheduler(maxDelay: Quiet * 2);
        await scheduler.StartAsync(cancel);

        var until = DateTime.UtcNow + Quiet * 5;

        while (DateTime.UtcNow < until)
        {
            scheduler.MarkStale();
            await Task.Delay(Quiet / 6, cancel);
        }

        (await RegenerationsAsync()).ShouldBeGreaterThanOrEqualTo(1);

        await scheduler.StopAsync(cancel);
    }

    [Fact]
    public async Task Nothing_marked_nothing_regenerated()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var scheduler = Scheduler(TimeSpan.FromMinutes(1));
        await scheduler.StartAsync(cancel);

        await Task.Delay(Quiet * 2, cancel);
        (await RegenerationsAsync()).ShouldBe(0);

        await scheduler.StopAsync(cancel);
    }
}
