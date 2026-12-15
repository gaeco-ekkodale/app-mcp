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
using Gaeco.Mcp.Infrastructure.Options;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// Several people talking to the server at once: what has to stay apart, and what happens when
/// every slot is taken.
/// </summary>
[Collection("postgres")]
public class ReaderSessionStoreTests(PostgresFixture fixture)
{
    private static readonly CallerContext Caller = new(
        "someone", "irrelevant", [Guid.NewGuid()], Guid.NewGuid());

    private ReaderSessionStore Store(int maxSessions) => new(
        new OptionsWrapper<PostgresOptions>(fixture.Options),
        new OptionsWrapper<QueryOptions>(new QueryOptions { MaxSessions = maxSessions }),
        NullLogger<ReaderSessionStore>.Instance);

    /// <summary>
    /// The property concurrency rests on: two conversations may both call a result $A, at the same
    /// time, and each sees only its own. A temporary table belongs to its connection, so nothing
    /// has to coordinate this - but nothing proves it except a test with two real connections.
    /// </summary>
    [Fact]
    public async Task Two_conversations_hold_different_results_under_the_same_handle_name()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");

        var store = Store(maxSessions: 10);

        try
        {
            var first = await store.GetOrCreateAsync("conversation-1", cancellationToken: TestContext.Current.CancellationToken);
            var second = await store.GetOrCreateAsync("conversation-2", cancellationToken: TestContext.Current.CancellationToken);

            await Task.WhenAll(
                first.QueryIntoHandleAsync(Caller, "SELECT 1 AS marker", "A", 5, cancellationToken: TestContext.Current.CancellationToken),
                second.QueryIntoHandleAsync(Caller, "SELECT 2 AS marker", "A", 5, cancellationToken: TestContext.Current.CancellationToken));

            var (_, rowsOfFirst, _) = await first.QueryAsync(Caller, "SELECT marker FROM h_a", 10, cancellationToken: TestContext.Current.CancellationToken);
            var (_, rowsOfSecond, _) = await second.QueryAsync(Caller, "SELECT marker FROM h_a", 10, cancellationToken: TestContext.Current.CancellationToken);

            Convert.ToInt32(rowsOfFirst.Single().Single()).ShouldBe(1);
            Convert.ToInt32(rowsOfSecond.Single().Single()).ShouldBe(2);
        }
        finally
        {
            await store.ReleaseAsync("conversation-1");
            await store.ReleaseAsync("conversation-2");
        }
    }

    /// <summary>
    /// At capacity the conversation quiet longest gives up its slot, and coming back simply opens
    /// a fresh one - without its handles, but without an error either.
    /// </summary>
    [Fact]
    public async Task At_capacity_the_idlest_conversation_is_closed_to_make_room()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");

        var store = Store(maxSessions: 2);

        try
        {
            var first = await store.GetOrCreateAsync("idle-one", cancellationToken: TestContext.Current.CancellationToken);
            await store.GetOrCreateAsync("busy-two", cancellationToken: TestContext.Current.CancellationToken);

            // The third conversation pushes out "idle-one", the least recently used.
            await store.GetOrCreateAsync("newcomer", cancellationToken: TestContext.Current.CancellationToken);

            var reopened = await store.GetOrCreateAsync("idle-one", cancellationToken: TestContext.Current.CancellationToken);

            reopened.ShouldNotBeSameAs(first, "the original session was closed to make room");
            reopened.Handles.ShouldBeEmpty();
        }
        finally
        {
            await store.ReleaseAsync("idle-one");
            await store.ReleaseAsync("busy-two");
            await store.ReleaseAsync("newcomer");
        }
    }
}
