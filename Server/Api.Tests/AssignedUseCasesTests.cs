// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;
using Gaeco.Graph.Projection;

using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Domain;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// The tools work only in the use cases assigned to this service, on top of the caller's rights.
/// </summary>
public class AssignedUseCasesTests
{
    private static readonly Guid Assigned = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static IGraphProjectionProgress Progress(bool listed, params Guid[] useCases)
    {
        var progress = Substitute.For<IGraphProjectionProgress>();
        progress.Current.Returns(new GraphProjectionProgress
        {
            Topics = useCases.ToDictionary(u => GraphTopics.Current(u), _ => new GraphTopicProgress()),
            Listed = listed
        });
        return progress;
    }

    private static QueryService Service(ISchemaQueries schema, IAssignedUseCases assigned) =>
        new(schema,
            Substitute.For<IReaderSessionStore>(),
            Substitute.For<IGraphStore>(),
            Substitute.For<IResultFilter>(),
            assigned,
            Microsoft.Extensions.Options.Options.Create(new QueryOptions()),
            NullLogger<QueryService>.Instance);

    [Fact]
    public void Takes_the_use_cases_of_the_graph_projection()
    {
        var current = new AssignedUseCases(Progress(listed: true, Assigned)).Current;

        current.UseCases.ShouldBe([Assigned]);
        current.Listed.ShouldBeTrue();
    }

    [Fact]
    public void Refuses_a_use_case_not_assigned_and_says_so()
    {
        var current = new AssignedUseCases(Progress(listed: true, Assigned)).Current;

        current.Refusal(Assigned).ShouldBeNull();
        current.Refusal(Other)!.ShouldContain("not assigned to this service");
    }

    [Fact]
    public void Refuses_until_listed_with_a_try_again()
    {
        var current = new AssignedUseCases(Progress(listed: false)).Current;

        current.Refusal(Assigned).ShouldBe(AssignedUseCaseState.StillListing);
    }

    [Fact]
    public async Task Lists_only_the_assigned_use_cases_the_caller_has_rights_in()
    {
        var schema = Substitute.For<ISchemaQueries>();
        schema.GetUseCasesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new UseCaseSummary(Assigned, "Assigned", 1, 1), new UseCaseSummary(Other, "Other", 1, 1)]);

        var service = Service(schema, new AssignedUseCases(Progress(listed: true, Assigned)));
        var listed = await service.ListUseCasesAsync(new CallerContext("alice", "s-1", [Planners], null), Cancel);

        listed.Select(u => u.Id).ShouldBe([Assigned]);
    }

    [Fact]
    public async Task A_chosen_use_case_no_longer_assigned_is_refused()
    {
        var schema = Substitute.For<ISchemaQueries>();
        var service = Service(schema, new AssignedUseCases(Progress(listed: true, Assigned)));

        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.DescribeSchemaAsync(new CallerContext("alice", "s-1", [Planners], Other), [], Cancel));

        error.Message.ShouldContain("not assigned to this service");
        await schema.DidNotReceive().DescribeAsync(
            Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }
}
