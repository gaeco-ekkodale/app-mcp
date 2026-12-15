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
using Gaeco.Graph.Projection.Entities;
using Gaeco.Graph.Projection.Testing;

using Gaeco.Mcp.Domain.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The graph the tools query is the union of what the use cases' state topics hold.
/// </summary>
[Collection("postgres")]
public class GraphUnionTests(PostgresFixture fixture)
{
    private static readonly Guid UseCaseA = Guid.Parse("77777777-0000-0000-0000-00000000000a");
    private static readonly Guid UseCaseB = Guid.Parse("77777777-0000-0000-0000-00000000000b");

    private static readonly Guid Building = Guid.Parse("b0000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Address = Guid.Parse("a0000000-0000-0000-0000-0000000000a1");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string AddressClass = "https://ibpdi.datacat.org/class/Address";
    private const string NameProperty = "https://ibpdi.datacat.org/property/Name";
    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";
    private const string HasAddress = "https://ibpdi.datacat.org/property/hasAddress";

    private readonly IGraphStore _store = Substitute.For<IGraphStore>();

    private readonly Assigned _assigned = new(UseCaseA, UseCaseB);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task ClearAsync() =>
        await fixture.ExecuteAsync("""
            DELETE FROM edge;
            DELETE FROM node;
            DELETE FROM graph_node;
            DELETE FROM graph_relation;
            DELETE FROM union_use_case;
            """);

    private async Task ApplyAsync(Guid useCaseId, StateEvent stateEvent)
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IGraphProjector>().ApplyAsync(useCaseId, stateEvent, Cancel);
    }

    private async Task ReconcileAsync()
    {
        await using var provider = Services();
        await provider.GetRequiredService<GraphUnionVisibility>().ReconcileAsync(Cancel);
    }

    private ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<McpDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddSingleton(_store);
        services.AddSingleton<IAssignedUseCases>(_assigned);
        services.AddScoped<GraphUnion>();
        services.AddSingleton<GraphUnionVisibility>();
        services.AddGraphProjection<McpDbContext>(o =>
        {
            o.ConsumerGroup = "mcp-graph-test";
            o.BootstrapServers = "localhost:9092";
        });
        services.AddGraphProjectionHandler<GraphUnionHandler>();
        services.AddGraphProjector<McpDbContext>();

        return services.BuildServiceProvider();
    }

    private static NodeState Node(Guid id, string classification, Dictionary<string, string?> values, string status = NodeStatus.Active) =>
        new() { NodeId = id.ToString(), Classification = classification, Version = 1, Status = status, Values = values, CausedBy = "test" };

    private async Task<Dictionary<string, string?>> PropertiesAsync(Guid nodeId)
    {
        await using var context = fixture.CreateContext();
        return await context.NodeProperties.Where(p => p.NodeId == nodeId)
            .ToDictionaryAsync(p => p.PropertyIdentifier, p => p.Value, Cancel);
    }

    [Fact]
    public async Task A_node_is_the_union_of_its_use_cases_until_none_holds_it()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ApplyAsync(UseCaseA, Node(Building, BuildingClass, new() { [NameProperty] = "Ost" }));
        await ApplyAsync(UseCaseB, Node(Building, BuildingClass, new() { [AreaProperty] = "4200", [NameProperty] = null }));

        (await PropertiesAsync(Building)).ShouldBe(new Dictionary<string, string?>
        {
            [NameProperty] = "Ost",
            [AreaProperty] = "4200"
        }, ignoreOrder: true);

        await ApplyAsync(UseCaseA, new NodeStateDeleted { NodeId = Building.ToString() });
        (await PropertiesAsync(Building)).Keys.ShouldBe([AreaProperty]);

        await ApplyAsync(UseCaseB, Node(Building, BuildingClass, new() { [AreaProperty] = "4200" }, NodeStatus.Archived));

        await using var context = fixture.CreateContext();
        (await context.Nodes.AnyAsync(n => n.Id == Building, Cancel)).ShouldBeFalse();
        await _store.Received(1).DeleteNodesAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { Building })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_relation_becomes_an_edge_once_both_ends_are_in_the_graph()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ApplyAsync(UseCaseA, Node(Building, BuildingClass, new() { [NameProperty] = "Ost" }));
        await ApplyAsync(UseCaseA, new RelationState
        {
            Subject = Building.ToString(), Predicate = HasAddress, Object = Address.ToString(), Version = 1, CausedBy = "test"
        });

        await using (var context = fixture.CreateContext())
            (await context.Edges.CountAsync(Cancel)).ShouldBe(0);

        await ApplyAsync(UseCaseB, Node(Address, AddressClass, new() { [NameProperty] = "Wilhelmstraße 1" }));

        await using (var context = fixture.CreateContext())
        {
            var edge = (await context.Edges.ToListAsync(Cancel)).ShouldHaveSingleItem();
            edge.SubjectId.ShouldBe(Building);
            edge.ObjectId.ShouldBe(Address);
            edge.SubjectClassification.ShouldBe(BuildingClass);
            edge.ObjectClassification.ShouldBe(AddressClass);
        }

        await ApplyAsync(UseCaseA, new RelationStateDeleted
        {
            Subject = Building.ToString(), Predicate = HasAddress, Object = Address.ToString()
        });

        await using (var context = fixture.CreateContext())
            (await context.Edges.CountAsync(Cancel)).ShouldBe(0);
    }

    [Fact]
    public async Task A_hidden_use_case_leaves_the_union_and_comes_back_when_visible_again()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        _assigned.UseCases = [UseCaseA, UseCaseB];

        await ApplyAsync(UseCaseA, Node(Building, BuildingClass, new() { [NameProperty] = "Ost" }));
        await ApplyAsync(UseCaseB, Node(Building, BuildingClass, new() { [AreaProperty] = "4200" }));
        await ApplyAsync(UseCaseB, Node(Address, AddressClass, new() { [NameProperty] = "Wilhelmstraße 1" }));
        await ApplyAsync(UseCaseB, new RelationState
        {
            Subject = Building.ToString(), Predicate = HasAddress, Object = Address.ToString(), Version = 1, CausedBy = "test"
        });
        await ReconcileAsync();

        _assigned.UseCases = [UseCaseA];
        await ReconcileAsync();

        (await PropertiesAsync(Building)).Keys.ShouldBe([NameProperty]);

        await using (var context = fixture.CreateContext())
        {
            (await context.Nodes.Select(n => n.Id).ToListAsync(Cancel)).ShouldBe([Building]);
            (await context.Edges.CountAsync(Cancel)).ShouldBe(0);
            (await context.UnionUseCases.Select(u => u.UseCaseId).ToListAsync(Cancel)).ShouldBe([UseCaseA]);
            (await context.Set<ProjectedNode>().CountAsync(n => n.UseCaseId == UseCaseB, Cancel)).ShouldBe(2);
        }

        await _store.Received(1).DeleteNodesAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { Address })), Arg.Any<CancellationToken>());

        // A batch of a visible use case takes nothing from the hidden one.
        await ApplyAsync(UseCaseA, Node(Building, BuildingClass, new() { [NameProperty] = "West" }));
        (await PropertiesAsync(Building)).ShouldBe(new Dictionary<string, string?> { [NameProperty] = "West" });

        _assigned.UseCases = [UseCaseA, UseCaseB];
        await ReconcileAsync();

        (await PropertiesAsync(Building)).ShouldBe(new Dictionary<string, string?>
        {
            [NameProperty] = "West",
            [AreaProperty] = "4200"
        }, ignoreOrder: true);

        await using (var context = fixture.CreateContext())
        {
            (await context.Nodes.CountAsync(Cancel)).ShouldBe(2);
            (await context.Edges.CountAsync(Cancel)).ShouldBe(1);
            (await context.UnionUseCases.CountAsync(Cancel)).ShouldBe(2);
        }
    }

    /// <summary>The assigned use cases, as a test sets them; always listed.</summary>
    private sealed class Assigned(params Guid[] useCases) : IAssignedUseCases
    {
        public HashSet<Guid> UseCases { get; set; } = [.. useCases];

        public AssignedUseCaseState Current => new(UseCases.ToHashSet(), Listed: true);
    }
}
