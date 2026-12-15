// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;

using Gaeco.Mcp.Api.Auth;

using Microsoft.AspNetCore.Http;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// The caller is read from the token: subject, session and the groups claim resolved to ids.
/// </summary>
public class CallerContextFactoryTests
{
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");
    private static readonly Guid UseCase = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private readonly IUserGroupProvider _groups = Substitute.For<IUserGroupProvider>();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private CallerContextFactory Factory(ClaimsPrincipal user, string? sessionId = null)
    {
        var context = new DefaultHttpContext { User = user };

        if (sessionId is not null)
            context.Request.Headers["Mcp-Session-Id"] = sessionId;

        return new CallerContextFactory(new HttpContextAccessor { HttpContext = context }, _groups);
    }

    private static ClaimsPrincipal Token(string subject, params string[] groups) =>
        new(new ClaimsIdentity(
            groups.Select(g => new Claim("groups", g)).Prepend(new Claim("sub", subject)),
            authenticationType: "Bearer"));

    [Fact]
    public async Task Resolves_every_groups_claim_of_the_token()
    {
        _groups.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([Planners]);

        var caller = await Factory(Token("alice", "/Planners", "/Portfolio/Controlling"), "s-1").CurrentAsync(Cancel);

        caller.Subject.ShouldBe("alice");
        caller.SessionId.ShouldBe("s-1");
        caller.UserGroupIds.ShouldBe([Planners]);
        caller.UseCaseId.ShouldBeNull();
        await _groups.Received(1).ResolveAsync(
            Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { "/Planners", "/Portfolio/Controlling" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Keeps_the_chosen_use_case_per_session_and_falls_back_to_the_subject()
    {
        _groups.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([Planners]);

        var factory = Factory(Token("alice", "/Planners"));
        factory.ChooseUseCase("user:alice", UseCase);

        var caller = await factory.CurrentAsync(Cancel);

        caller.SessionId.ShouldBe("user:alice");
        caller.UseCaseId.ShouldBe(UseCase);
    }

    [Fact]
    public async Task An_unauthenticated_request_is_refused_before_any_group_is_resolved()
    {
        var attempt = () => Factory(new ClaimsPrincipal(new ClaimsIdentity())).CurrentAsync(Cancel);

        await attempt.ShouldThrowAsync<UnauthorizedAccessException>();
        await _groups.DidNotReceiveWithAnyArgs().ResolveAsync(default!, default);
    }
}
