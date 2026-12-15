// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Testing;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The access rights as Gaeco.Access.Projection applies them, and the resolved rights
/// (<c>visible_property</c>) its handler rebuilds in the same transaction.
/// </summary>
[Collection("postgres")]
public class AccessProjectionTests(PostgresFixture fixture)
{
    private static readonly Guid Guideline = Guid.Parse("30000000-0000-0000-0000-000000000003");
    private static readonly Guid UseCase = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");
    private static readonly Guid Visitors = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000032");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";

    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";
    private const string YearProperty = "https://ibpdi.datacat.org/property/YearOfConstruction";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task ClearAsync() =>
        await fixture.ExecuteAsync("""
            DELETE FROM visible_property;
            DELETE FROM gaeco_access_classification_rights;
            DELETE FROM gaeco_access_user_group;
            DELETE FROM gaeco_access_checkpoint;
            DELETE FROM guideline_entry;
            DELETE FROM guideline_classification;
            DELETE FROM classification_property;
            DELETE FROM classification;
            """);

    /// <summary>The registrations of Program.cs that the projection and its handler need.</summary>
    private ServiceProvider Services(bool withFailingHandler = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<McpDbContext>(o => o.UseNpgsql(fixture.ConnectionString));
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddAccessProjection<McpDbContext>(o =>
        {
            o.ConsumerGroup = "mcp-access-test";
            o.BootstrapServers = "localhost:9092";
        });
        services.AddAccessProjectionHandler<VisiblePropertyRebuildHandler>();
        services.AddAccessProjector<McpDbContext>();

        if (withFailingHandler)
            services.AddAccessProjectionHandler<FailingHandler>();

        return services.BuildServiceProvider();
    }

    private async Task ApplyAsync(AccessEvent accessEvent, bool withFailingHandler = false)
    {
        await using var provider = Services(withFailingHandler);
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAccessProjector>().ApplyAsync(accessEvent, Cancel);
    }

    private static ClassificationRightsUpserted Upserted(Guid group, params (string Property, string Right)[] rights) =>
        new()
        {
            UseCaseId = UseCase,
            UserGroupId = group,
            ClassificationIdentifier = BuildingClass,
            Properties = rights
                .OrderBy(r => r.Property, StringComparer.Ordinal)
                .Select(r => new PropertyRightContent { PropertyIdentifier = r.Property, Right = r.Right })
                .ToList()
        };

    private static ClassificationRightsDeleted Deleted(Guid group) =>
        new() { UseCaseId = UseCase, UserGroupId = group, ClassificationIdentifier = BuildingClass };

    private async Task DefineBuildingAsync()
    {
        await using var context = fixture.CreateContext();
        await new CatalogRepository(context, NullLogger<CatalogRepository>.Instance).ReplaceGuidelineClassificationAsync(
            new GuidelineClassification
            {
                GuidelineId = Guideline, ClassificationIdentifier = BuildingClass, DisplayName = "Building"
            },
            [
                Entry("cp-area", AreaProperty, "Gross Floor Area", 0),
                Entry("cp-year", YearProperty, "Year Of Construction", 1)
            ],
            Cancel);

        static GuidelineEntry Entry(string cpId, string property, string name, int ordinal) =>
            new()
            {
                GuidelineId = Guideline,
                ClassificationIdentifier = BuildingClass,
                ClassificationPropertyId = cpId,
                PropertyIdentifier = property,
                Ordinal = ordinal,
                DisplayName = name,
                DataType = "numeric"
            };
    }

    private async Task<List<(Guid Group, string Property, PropertyRight Right)>> VisibleAsync()
    {
        await using var context = fixture.CreateContext();

        var rows = await context.VisibleProperties
            .AsNoTracking()
            .Where(v => v.UseCaseId == UseCase)
            .ToListAsync(Cancel);

        return rows
            .OrderBy(v => v.UserGroupId)
            .ThenBy(v => v.PropertyIdentifier, StringComparer.Ordinal)
            .Select(v => (v.UserGroupId, v.PropertyIdentifier, v.AccessRight))
            .ToList();
    }

    /// <summary>
    /// Each group gets its own rows, Write and Read as their PropertyRight numbers, and only for the
    /// properties a guideline defines.
    /// </summary>
    [Fact]
    public async Task An_upsert_resolves_into_visible_property()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        await DefineBuildingAsync();

        await ApplyAsync(Upserted(Planners,
            (AreaProperty, AccessRights.Read), (YearProperty, AccessRights.Write), ("p-undefined", AccessRights.Read)));
        await ApplyAsync(Upserted(Visitors, (AreaProperty, AccessRights.Read)));

        (await VisibleAsync()).ShouldBe(
        [
            (Planners, AreaProperty, PropertyRight.Read),
            (Planners, YearProperty, PropertyRight.Write),
            (Visitors, AreaProperty, PropertyRight.Read)
        ]);
    }

    /// <summary>An upsert is the complete state: a property it no longer lists is withdrawn.</summary>
    [Fact]
    public async Task A_replacing_upsert_withdraws_what_it_no_longer_lists()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        await DefineBuildingAsync();

        await ApplyAsync(Upserted(Planners, (AreaProperty, AccessRights.Read), (YearProperty, AccessRights.Write)));
        await ApplyAsync(Upserted(Planners, (AreaProperty, AccessRights.Write)));

        (await VisibleAsync()).ShouldBe([(Planners, AreaProperty, PropertyRight.Write)]);
    }

    /// <summary>A deletion withdraws the rights of its group and leaves the other groups alone.</summary>
    [Fact]
    public async Task A_deletion_withdraws_the_rights_of_that_group_only()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        await DefineBuildingAsync();

        await ApplyAsync(Upserted(Planners, (AreaProperty, AccessRights.Read), (YearProperty, AccessRights.Write)));
        await ApplyAsync(Upserted(Visitors, (AreaProperty, AccessRights.Read)));
        await ApplyAsync(Deleted(Planners));

        (await VisibleAsync()).ShouldBe([(Visitors, AreaProperty, PropertyRight.Read)]);
    }

    /// <summary>
    /// The rebuild runs inside the event's transaction: when a later handler fails, neither the
    /// rights nor the resolved rights are kept, and the event can be retried.
    /// </summary>
    [Fact]
    public async Task A_failing_event_keeps_neither_the_rights_nor_the_resolved_rights()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();
        await DefineBuildingAsync();

        var attempt = () => ApplyAsync(Upserted(Planners, (AreaProperty, AccessRights.Read)), withFailingHandler: true);

        await attempt.ShouldThrowAsync<InvalidOperationException>();

        (await VisibleAsync()).ShouldBeEmpty();

        await using var context = fixture.CreateContext();
        (await context.Database.SqlQueryRaw<int>(
                """SELECT count(*)::int AS "Value" FROM gaeco_access_classification_rights""")
            .SingleAsync(Cancel)).ShouldBe(0);
    }

    /// <summary>
    /// Rights may arrive before the guideline they refer to. They resolve to nothing until then, and
    /// the guideline's rebuild finds the use case through the access projection.
    /// </summary>
    [Fact]
    public async Task Rights_ahead_of_their_guideline_resolve_when_it_arrives()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ApplyAsync(Upserted(Planners, (AreaProperty, AccessRights.Read)));
        (await VisibleAsync()).ShouldBeEmpty();

        await DefineBuildingAsync();

        await using var context = fixture.CreateContext();
        var catalog = new CatalogRepository(context, NullLogger<CatalogRepository>.Instance);

        var useCases = await catalog.GetUseCasesNamingAsync([BuildingClass], Cancel);
        useCases.ShouldBe([UseCase]);

        await catalog.RebuildVisiblePropertiesAsync(UseCase, [BuildingClass], Cancel);

        (await VisibleAsync()).ShouldBe([(Planners, AreaProperty, PropertyRight.Read)]);
    }

    /// <summary>
    /// The groups claim resolves against the projected user groups: a path matches exactly, at any
    /// depth, a bare name only a top-level group; unknown groups are left out.
    /// </summary>
    [Fact]
    public async Task The_groups_claim_resolves_against_the_projected_user_groups()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ApplyAsync(new UserGroupUpserted { UserGroupId = Planners, Name = "Planners", Path = "/Planners" });
        await ApplyAsync(new UserGroupUpserted { UserGroupId = Visitors, Name = "Visitors", Path = "/Portfolio/Visitors" });

        (await ResolveAsync("/Planners")).ShouldBe([Planners]);
        (await ResolveAsync("Planners")).ShouldBe([Planners]);
        (await ResolveAsync("/Portfolio/Visitors")).ShouldBe([Visitors]);
        (await ResolveAsync("Visitors")).ShouldBeEmpty();
        (await ResolveAsync("/planners", "/Unknown")).ShouldBeEmpty();
        (await ResolveAsync("/Planners", "/Portfolio/Visitors", "/Unknown"))
            .ShouldBe([Planners, Visitors], ignoreOrder: true);
    }

    /// <summary>A renamed group resolves under its new path only, a deleted one not at all.</summary>
    [Fact]
    public async Task A_renamed_or_deleted_group_follows_its_events()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await ClearAsync();

        await ApplyAsync(new UserGroupUpserted { UserGroupId = Planners, Name = "Planners", Path = "/Planners" });
        await ApplyAsync(new UserGroupUpserted { UserGroupId = Planners, Name = "Design", Path = "/Design" });

        (await ResolveAsync("/Planners")).ShouldBeEmpty();
        (await ResolveAsync("/Design")).ShouldBe([Planners]);

        await ApplyAsync(new UserGroupDeleted { UserGroupId = Planners });

        (await ResolveAsync("/Design")).ShouldBeEmpty();
    }

    private async Task<IReadOnlyList<Guid>> ResolveAsync(params string[] groupClaims)
    {
        await using var provider = Services();
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAccessCatalog>()
            .ResolveUserGroupIdsAsync(groupClaims, Cancel);
    }

    /// <summary>Fails every upsert, after the rebuild has run.</summary>
    private sealed class FailingHandler : IAccessProjectionHandler
    {
        public Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken) =>
            changes.UpsertedClassificationRights.Count > 0
                ? throw new InvalidOperationException("A later handler failed.")
                : Task.CompletedTask;
    }
}
