// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;

using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// From a guideline event to the rows this service keeps, and what has to follow a change.
/// </summary>
public class GuidelineIngestServiceTests
{
    private static readonly Guid GuidelineId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid UseCase = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";

    private static ClassificationPropertyContent Cp(string? id, string? propertyId, string? name = null,
        string? storageType = null, IReadOnlyList<EnumItemContent>? enums = null) =>
        new()
        {
            Identifier = id,
            Property = propertyId is null && name is null
                ? null
                : new PropertyContent { Identifier = propertyId, Name = name, StorageType = storageType, Enums = enums }
        };

    private static ClassificationContent Building(params ClassificationPropertyContent[] properties) =>
        new() { Identifier = BuildingClass, Name = "Building", Description = "A building.", Properties = properties };

    [Fact]
    public void Projects_the_classification_and_its_classification_properties()
    {
        var projected = GuidelineIngestService.Project(GuidelineId, Building(
            Cp("cp-area", "p-area", "Gross Floor Area", "Real"),
            Cp("cp-status", "p-status", "Status", "String",
            [
                new EnumItemContent { Id = "e1", Values = new Dictionary<string, string> { ["de"] = "aktiv", ["en"] = "active" } },
                new EnumItemContent { Id = "e2", Values = new Dictionary<string, string> { ["de"] = "aktiv" } }
            ])));

        projected.ShouldNotBeNull();
        var (classification, entries) = projected.Value;

        classification.GuidelineId.ShouldBe(GuidelineId);
        classification.ClassificationIdentifier.ShouldBe(BuildingClass);
        classification.DisplayName.ShouldBe("Building");
        classification.Description.ShouldBe("A building.");

        entries.Count.ShouldBe(2);
        entries[0].ClassificationPropertyId.ShouldBe("cp-area");
        entries[0].PropertyIdentifier.ShouldBe("p-area");
        entries[0].DataType.ShouldBe("numeric");
        entries[0].EnumValues.ShouldBeNull();
        entries[0].Ordinal.ShouldBe(0);

        entries[1].DataType.ShouldBe("text");
        entries[1].EnumValues.ShouldBe(["aktiv", "active"]);
        entries[1].Ordinal.ShouldBe(1);
    }

    /// <summary>
    /// A classification property without both identifiers cannot be keyed; of a repeated id only
    /// the first is kept.
    /// </summary>
    [Fact]
    public void Skips_what_cannot_be_keyed_and_keeps_the_first_of_a_repeated_id()
    {
        var projected = GuidelineIngestService.Project(GuidelineId, Building(
            Cp(null, "p-1", "No cp id"),
            Cp("cp-2", null, "No property id"),
            Cp("cp-3", "p-3", "First"),
            Cp("cp-3", "p-other", "Repeated"),
            Cp("cp-4", "p-4")));

        var entries = projected!.Value.Entries;

        entries.Select(e => e.PropertyIdentifier).ShouldBe(["p-3", "p-4"]);
        entries.Select(e => e.Ordinal).ShouldBe([2, 4], "the position in the guideline, gaps and all");
        entries[1].DisplayName.ShouldBe("p-4", "a property without a name is called by its identifier");
    }

    [Fact]
    public void A_classification_without_identifier_projects_to_nothing()
    {
        GuidelineIngestService.Project(GuidelineId, new ClassificationContent { Name = "Nameless" }).ShouldBeNull();
    }

    [Fact]
    public void A_classification_without_name_is_called_by_its_identifier()
    {
        var projected = GuidelineIngestService.Project(
            GuidelineId, new ClassificationContent { Identifier = BuildingClass });

        projected!.Value.Classification.DisplayName.ShouldBe(BuildingClass);
        projected.Value.Entries.ShouldBeEmpty();
    }

    /// <summary>
    /// The resolved rights follow at once, for the use cases naming the classification and only
    /// for it; the views are merely marked stale.
    /// </summary>
    [Fact]
    public async Task An_upsert_marks_the_views_stale_and_rebuilds_the_rights_naming_it()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var views = Substitute.For<IViewRefresh>();

        catalog.ReplaceGuidelineClassificationAsync(default!, default!, Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs([BuildingClass]);
        catalog.GetUseCasesNamingAsync(default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([UseCase]);

        var ingest = new GuidelineIngestService(catalog, views, NullLogger<GuidelineIngestService>.Instance);

        await ingest.OnBatchAppliedAsync(
            new GuidelineChanges
            {
                UpsertedClassifications =
                [
                    new ClassificationUpsertedChange
                    {
                        GuidelineId = GuidelineId,
                        ClassificationIdentifier = BuildingClass,
                        Classification = Building(Cp("cp", "p"))
                    }
                ]
            },
            TestContext.Current.CancellationToken);

        await catalog.Received(1).ReplaceGuidelineClassificationAsync(
            Arg.Is<GuidelineClassification>(c => c.GuidelineId == GuidelineId && c.ClassificationIdentifier == BuildingClass),
            Arg.Is<IReadOnlyList<GuidelineEntry>>(e => e.Count == 1),
            Arg.Any<CancellationToken>());

        views.Received(1).MarkStale();

        await catalog.Received(1).RebuildVisiblePropertiesAsync(
            UseCase,
            Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { BuildingClass })),
            Arg.Any<CancellationToken>());
    }

    /// <summary>A deletion that finds nothing - delivered twice, say - sets nothing in motion.</summary>
    [Fact]
    public async Task A_deletion_that_changed_nothing_rebuilds_nothing()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var views = Substitute.For<IViewRefresh>();

        catalog.DeleteGuidelineAsync(default, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([]);

        var ingest = new GuidelineIngestService(catalog, views, NullLogger<GuidelineIngestService>.Instance);
        await ingest.OnBatchAppliedAsync(
            new GuidelineChanges { DeletedGuidelines = [new GuidelineDeletedChange { GuidelineId = GuidelineId, Name = "g" }] },
            TestContext.Current.CancellationToken);

        views.DidNotReceive().MarkStale();
        await catalog.DidNotReceiveWithAnyArgs().GetUseCasesNamingAsync(default!, Arg.Any<CancellationToken>());
        await catalog.DidNotReceiveWithAnyArgs().RebuildVisiblePropertiesAsync(default, default, Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The classifications of a batch are followed once: one lookup of the use cases, one rebuild
    /// per use case.
    /// </summary>
    [Fact]
    public async Task A_batch_rebuilds_each_use_case_once()
    {
        var catalog = Substitute.For<ICatalogRepository>();
        var views = Substitute.For<IViewRefresh>();

        catalog.DeleteGuidelineClassificationAsync(default, default!, Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(["a"], ["b"]);
        catalog.GetUseCasesNamingAsync(default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([UseCase]);

        var ingest = new GuidelineIngestService(catalog, views, NullLogger<GuidelineIngestService>.Instance);

        await ingest.OnBatchAppliedAsync(
            new GuidelineChanges
            {
                DeletedClassifications =
                [
                    new ClassificationDeletedChange { GuidelineId = GuidelineId, ClassificationIdentifier = "a" },
                    new ClassificationDeletedChange
                    {
                        GuidelineId = GuidelineId,
                        ClassificationIdentifier = "b",
                        Reason = ClassificationRemovalReason.ReferencedOnly
                    }
                ]
            },
            TestContext.Current.CancellationToken);

        await catalog.Received(1).GetUseCasesNamingAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
        await catalog.Received(1).RebuildVisiblePropertiesAsync(
            UseCase,
            Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { "a", "b" })),
            Arg.Any<CancellationToken>());
    }
}
