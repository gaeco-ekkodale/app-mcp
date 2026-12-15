// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Infrastructure.Repositories;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// What describe_schema is built from: the reduction to one caller's rights, and the naming of
/// what those rights do not reach.
/// </summary>
[Collection("postgres")]
public class SchemaQueriesTests(PostgresFixture fixture)
{
    private static readonly Guid UseCase = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid Facility = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000011");

    private static readonly Guid Building = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid Sensor = Guid.Parse("dddddddd-0000-0000-0000-000000000002");

    private const string BuildingClass = "https://ibpdi.datacat.org/class/Building";
    private const string SensorClass = "https://ibpdi.datacat.org/class/Sensor";
    private const string AreaProperty = "https://ibpdi.datacat.org/property/GrossFloorArea";
    private const string ValueProperty = "https://ibpdi.datacat.org/property/MeasuredValue";

    private static readonly Guid OtherUseCase = Guid.Parse("44444444-4444-4444-4444-555555555555");
    private static readonly Guid Technicians = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000012");

    private const string MeterClass = "https://ibpdi.datacat.org/class/Meter";

    /// <summary>
    /// The use case knows buildings and sensors; the caller's group may only read buildings.
    /// </summary>
    /// <remarks>
    /// What the use case knows comes from its access rights alone. The sensor is known through a
    /// right of another group; the meter only through a right of another use case, so it must not
    /// appear.
    /// </remarks>
    private async Task SeedAsync()
    {
        await fixture.ExecuteAsync($"""
            DELETE FROM visible_property;
            DELETE FROM gaeco_access_classification_rights;
            DELETE FROM guideline_entry;
            DELETE FROM guideline_classification;
            DELETE FROM node;
            DELETE FROM classification_property;
            DELETE FROM classification;
            DELETE FROM ontology_relation;

            INSERT INTO classification (identifier, display_name, description, view_name) VALUES
              ('{BuildingClass}', 'Building', NULL, 'v_building'),
              ('{SensorClass}',   'Sensor',   NULL, 'v_sensor'),
              ('{MeterClass}',    'Meter',    NULL, 'v_meter');

            INSERT INTO classification_property
              (classification_identifier, property_identifier, display_name, column_name,
               data_type, enum_values, description)
            VALUES
              ('{BuildingClass}', '{AreaProperty}',  'Gross Floor Area', 'gross_floor_area',
               'numeric', NULL, NULL),
              ('{SensorClass}',   '{ValueProperty}', 'Measured Value',   'measured_value',
               'numeric', NULL, NULL);

            INSERT INTO gaeco_access_classification_rights
              (use_case_id, user_group_id, classification_identifier, content_hash, properties, updated_at)
            VALUES
              ('{UseCase}',      '{Facility}',    '{BuildingClass}', 'r-1',
               jsonb_build_object('{AreaProperty}', 'Read'), now()),
              ('{UseCase}',      '{Technicians}', '{SensorClass}',   'r-2',
               jsonb_build_object('{ValueProperty}', 'Read'), now()),
              ('{OtherUseCase}', '{Technicians}', '{MeterClass}',    'r-3',
               jsonb_build_object('p-meter', 'Read'), now());

            INSERT INTO node (id, classification_identifier, name, updated_at) VALUES
              ('{Building}', '{BuildingClass}', 'Hauptgebäude Ost', now()),
              ('{Sensor}',   '{SensorClass}',   'Fühler 7',         now());

            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Facility}', '{UseCase}', '{BuildingClass}', '{AreaProperty}', 2);
            """);
    }

    /// <summary>
    /// What exists beyond the caller's rights is named, so "you have no right to that" can be said
    /// instead of the false "that does not exist".
    /// </summary>
    [Fact]
    public async Task Names_what_the_rights_do_not_reach()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var context = fixture.CreateContext();
        var schema = await new SchemaQueries(context).DescribeAsync(UseCase, [Facility], [], TestContext.Current.CancellationToken);

        schema.Classifications.ShouldHaveSingleItem().Name.ShouldBe("Building");
        schema.Withheld.ShouldHaveSingleItem().ShouldBe("Sensor");
    }

    /// <summary>
    /// The classifications a traversal may pass through: those of the caller's groups in the chosen
    /// use case, as the node policy sees them.
    /// </summary>
    [Fact]
    public async Task Lists_the_visible_classifications_of_the_caller_in_the_use_case()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await fixture.ExecuteAsync($"""
            INSERT INTO visible_property
              (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
            VALUES
              ('{Technicians}', '{UseCase}',      '{SensorClass}', '{ValueProperty}', 2),
              ('{Facility}',    '{OtherUseCase}', '{MeterClass}',  'p-meter',         2);
            """);

        await using var context = fixture.CreateContext();
        var queries = new SchemaQueries(context);
        var cancel = TestContext.Current.CancellationToken;

        (await queries.GetVisibleClassificationsAsync(UseCase, [Facility], cancel)).ShouldBe([BuildingClass]);
        (await queries.GetVisibleClassificationsAsync(UseCase, [Facility, Technicians], cancel))
            .ShouldBe([BuildingClass, SensorClass], ignoreOrder: true);
        (await queries.GetVisibleClassificationsAsync(OtherUseCase, [Technicians], cancel)).ShouldBeEmpty();
        (await queries.GetVisibleClassificationsAsync(UseCase, [], cancel)).ShouldBeEmpty();
    }

    /// <summary>
    /// A caller whose groups grant nothing still learns what the use case is about - and only that:
    /// the meter belongs to another use case and is not named.
    /// </summary>
    [Fact]
    public async Task Without_any_right_everything_is_withheld_by_name()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var context = fixture.CreateContext();
        var schema = await new SchemaQueries(context).DescribeAsync(UseCase, [Guid.NewGuid()], [], TestContext.Current.CancellationToken);

        schema.Classifications.ShouldBeEmpty();
        schema.Withheld.ShouldBe(["Building", "Sensor"], ignoreOrder: true);
    }

    /// <summary>
    /// Columns come back only for the views asked about; the rest stay counted.
    /// </summary>
    [Fact]
    public async Task Lists_columns_only_for_the_views_asked_about()
    {
        Assert.SkipUnless(fixture.Available, "Set MCP_TEST_POSTGRES to run this.");
        await SeedAsync();

        await using var context = fixture.CreateContext();
        var queries = new SchemaQueries(context);

        var index = await queries.DescribeAsync(UseCase, [Facility], [], cancellationToken: TestContext.Current.CancellationToken);
        index.Classifications.Single().Properties.ShouldBeEmpty("no view was asked about");
        index.Classifications.Single().ColumnCount.ShouldBe(1);

        var listed = await queries.DescribeAsync(UseCase, [Facility], ["v_building"], cancellationToken: TestContext.Current.CancellationToken);
        listed.Classifications.Single().Properties.ShouldHaveSingleItem()
            .ColumnName.ShouldBe("gross_floor_area");
    }
}
