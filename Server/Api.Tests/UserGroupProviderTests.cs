// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;

using Gaeco.Mcp.Api.Auth;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// The groups claim of a token, resolved against the user groups of the access projection.
/// </summary>
public class UserGroupProviderTests
{
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");
    private static readonly Guid Controlling = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000033");

    private readonly IAccessCatalog _catalog = Substitute.For<IAccessCatalog>();
    private readonly RecordingLogger<UserGroupProvider> _logger = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private UserGroupProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _catalog);

        return new UserGroupProvider(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _logger);
    }

    private void Resolves(params Guid[] ids) =>
        _catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(ids);

    [Fact]
    public async Task Passes_the_claims_to_the_catalog_and_returns_its_ids()
    {
        Resolves(Planners, Controlling);

        var groups = await Provider().ResolveAsync(["/Planners", "/Portfolio/Controlling"], Cancel);

        groups.ShouldBe([Planners, Controlling]);
        await _catalog.Received(1).ResolveUserGroupIdsAsync(
            Arg.Is<IEnumerable<string>>(c => c.SequenceEqual(new[] { "/Planners", "/Portfolio/Controlling" })),
            Arg.Any<CancellationToken>());
        _logger.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_token_without_groups_resolves_to_none_without_a_query()
    {
        var groups = await Provider().ResolveAsync([], Cancel);

        groups.ShouldBeEmpty();
        await _catalog.DidNotReceiveWithAnyArgs().ResolveUserGroupIdsAsync(default!, default);
    }

    [Fact]
    public async Task A_group_the_projection_does_not_know_is_left_out_and_logged()
    {
        Resolves(Planners);

        var groups = await Provider().ResolveAsync(["/Planners", "/Unknown"], Cancel);

        groups.ShouldBe([Planners]);
        _logger.Warnings.ShouldHaveSingleItem().ShouldContain("/Unknown");
    }

    /// <summary>A bare name and the path of the same top-level group name one group, not two.</summary>
    [Fact]
    public async Task A_name_and_the_path_of_the_same_group_are_not_reported_as_unknown()
    {
        Resolves(Planners);

        var groups = await Provider().ResolveAsync(["Planners", "/Planners"], Cancel);

        groups.ShouldBe([Planners]);
        _logger.Warnings.ShouldBeEmpty();
    }

    /// <summary>
    /// An outage must not look like a user without rights, which an empty list would.
    /// </summary>
    [Fact]
    public async Task A_failing_lookup_throws_rather_than_resolving_to_no_groups()
    {
        _catalog.ResolveUserGroupIdsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("database down"));

        var attempt = () => Provider().ResolveAsync(["/Planners"], Cancel);

        await attempt.ShouldThrowAsync<InvalidOperationException>();
    }
}

/// <summary>Keeps the warnings a test wants to look at.</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<string> Warnings { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Warning)
            Warnings.Add(formatter(state, exception));
    }
}
