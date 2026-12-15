// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;

using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The use cases as Gaeco.UseCase.Projection applies them, and the names list_use_cases takes
/// from there.
/// </summary>
[Collection("postgres")]
public class UseCaseProjectionTests(PostgresFixture fixture)
{
    private static readonly Guid UseCase = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly Guid UnrightedUseCase = Guid.Parse("88888888-8888-8888-8888-999999999999");

    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000041");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The planners may read the area in <see cref="UseCase"/>; no use case is named yet.</summary>
    private async Task SeedAsync() =>
        await fixture.ExecuteAsync($"""
            DELETE FROM visible_property;
            DELETE FROM gaeco_usecase_use_case;
            DELETE FROM gaeco_usecase_checkpoint;

            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Planners}', '{UseCase}', '{BuildingClass}', '{AreaProperty}', 2);
            """);

    /// <summary>The registrations of Program.cs that the projection needs.</summary>
    private ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<McpDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddUseCaseProjection<McpDbContext>(o =>
        {
            o.ConsumerGroup = "mcp-usecase-test";
            o.BootstrapServers = "localhost:9092";
        });
        services.AddUseCaseProjector<McpDbContext>();

        return services.BuildServiceProvider();
    }

    private async Task ApplyAsync(UseCaseEvent useCaseEvent)
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Cancel);
    }

    private async Task<IReadOnlyList<Domain.Query.UseCaseSummary>> ListAsync()
    {
        await using var context = fixture.CreateContext();
        return await new SchemaQueries(context).GetUseCasesAsync([Planners], Cancel);
    }

    /// <summary>
    /// The name comes from the projection, and a rename replaces it.
    /// </summary>
    [Fact]
    public async Task A_use_case_is_listed_by_its_projected_name()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await ApplyAsync(new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        (await ListAsync()).Single().Name.ShouldBe("Fire protection");

        await ApplyAsync(new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire safety", Description = "Walls" });
        var listed = (await ListAsync()).ShouldHaveSingleItem();
        listed.Id.ShouldBe(UseCase);
        listed.Name.ShouldBe("Fire safety");
        listed.ClassificationCount.ShouldBe(1);
        listed.PropertyCount.ShouldBe(1);
    }

    /// <summary>
    /// The rights decide what is listed: a name alone lists nothing, and a deleted name hides
    /// nothing the caller has rights in.
    /// </summary>
    [Fact]
    public async Task The_rights_decide_what_is_listed_and_the_projection_only_names_it()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await ApplyAsync(new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        await ApplyAsync(new UseCaseUpserted { UseCaseId = UnrightedUseCase, Name = "Leasing" });

        (await ListAsync()).Select(u => u.Id).ShouldBe([UseCase]);

        await ApplyAsync(new UseCaseDeleted { UseCaseId = UseCase });

        var listed = (await ListAsync()).ShouldHaveSingleItem();
        listed.Id.ShouldBe(UseCase);
        listed.Name.ShouldBeNull();
    }

    /// <summary>
    /// A new projection identity empties the use cases and their checkpoint, so the topic replays
    /// like every other.
    /// </summary>
    [Fact]
    public async Task A_new_projection_identity_empties_the_use_cases_and_their_checkpoint()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await ApplyAsync(new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        await fixture.ExecuteAsync($"""
            INSERT INTO gaeco_usecase_checkpoint (consumer_group, topic, partition, next_offset, topic_id, updated_at)
            VALUES ('mcp-usecase-test', '{UseCaseTopics.UseCases}', 0, 7, NULL, now());

            DELETE FROM projection_identity;
            """);

        var services = new ServiceCollection();
        services.AddDbContext<McpDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddSingleton(Substitute.For<IGraphStore>());
        await using var provider = services.BuildServiceProvider();

        var minted = await new ProjectionIdentityProvider(
                provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ProjectionIdentityProvider>.Instance)
            .EnsureAsync(Cancel);

        minted.ShouldBeTrue();

        await using var context = fixture.CreateContext();
        (await context.Database
            .SqlQueryRaw<int>(
                """
                SELECT ((SELECT count(*) FROM gaeco_usecase_use_case)
                      + (SELECT count(*) FROM gaeco_usecase_checkpoint))::int AS "Value"
                """)
            .SingleAsync(Cancel)).ShouldBe(0);
    }
}
