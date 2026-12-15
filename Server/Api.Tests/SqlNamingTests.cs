// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;

using Gaeco.Mcp.Domain.Schema;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// Minting the names a model has to type.
/// </summary>
/// <remarks>
/// These names end up in the model context and in the queries it writes back, so they have to be
/// stable across runs: a column learned in one conversation has to still be there in the next.
/// </remarks>
public class SqlNamingTests
{
    [Theory]
    [InlineData("https://ibpdi.datacat.org/class/Building", "v_building")]
    [InlineData("https://ibpdi.datacat.org/class/IfcDoor", "v_ifc_door")]
    [InlineData("https://example.org/ns#PostalAddress", "v_postal_address")]
    public void Turns_a_class_uri_into_a_view_name(string uri, string expected)
    {
        SqlNaming.ClassificationView(uri).ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://ibpdi.datacat.org/property/hasAddress", "r_has_address")]
    public void Turns_a_property_uri_into_a_relation_view_name(string uri, string expected)
    {
        SqlNaming.RelationView(uri).ShouldBe(expected);
    }

    [Fact]
    public void Turns_a_property_uri_into_a_column_name()
    {
        SqlNaming.Column("https://ibpdi.datacat.org/property/GrossFloorArea", "Gross Floor Area")
            .ShouldBe("gross_floor_area");
    }

    /// <summary>
    /// A URI whose last segment is a GUID says nothing, so the guideline name is used instead.
    /// </summary>
    /// <remarks>
    /// This is not hypothetical tidying: a column called <c>c1f2_4a</c> is one a model cannot
    /// reason about, and it would have to be told what it means in every schema description.
    /// </remarks>
    [Fact]
    public void Falls_back_to_the_guideline_name_when_the_uri_is_opaque()
    {
        SqlNaming.Column("https://example.org/p/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Year Of Construction")
            .ShouldBe("year_of_construction");
    }

    [Fact]
    public void Names_the_ends_of_a_relation_after_their_classifications()
    {
        SqlNaming.EndpointColumn("https://ibpdi.datacat.org/class/Building").ShouldBe("building_id");
        SqlNaming.EndpointColumn("https://ibpdi.datacat.org/class/Address").ShouldBe("address_id");
    }

    [Theory]
    [InlineData("Real", "numeric")]
    // numeric, not integer: the guideline declares latitude an integer while the data is decimal,
    // and a numeric column answers with 37.88 where an integer column answers with nothing.
    [InlineData("Integer", "numeric")]
    [InlineData("Boolean", "boolean")]
    [InlineData("DateTime", "timestamptz")]
    [InlineData("String", "text")]
    [InlineData("SomethingNobodyHasSeen", "text")]
    [InlineData(null, "text")]
    public void Maps_a_storage_type_to_a_sql_type(string? storageType, string expected)
    {
        SqlNaming.DataType(storageType).ShouldBe(expected);
    }

    /// <summary>
    /// Two classifications whose URIs end in the same word must not share a view.
    /// </summary>
    /// <remarks>
    /// Without this the second one silently replaces the first, and a whole classification
    /// disappears with no error anywhere.
    /// </remarks>
    [Fact]
    public void Keeps_two_names_that_would_collide_apart()
    {
        var names = new UniqueNames();

        names.Take("v_building").ShouldBe("v_building");
        names.Take("v_building").ShouldBe("v_building_2");
        names.Take("v_building").ShouldBe("v_building_3");
    }

    /// <summary>
    /// Many collisions on one name cost one step each, not one scan each.
    /// </summary>
    /// <remarks>
    /// This is a timing test, which is not something to reach for lightly - but the behaviour it
    /// guards is not visible in the result. Restarting the counter at 2 on every call produces the
    /// same names it does now; it just takes a number of steps that grows with the square of the
    /// collisions. IFC declares four object properties over two hundred thousand pairs of classes,
    /// and at that size the ingest stops finishing rather than getting slow. A second is several
    /// hundred times what the correct implementation needs and a small fraction of what the
    /// quadratic one does.
    /// </remarks>
    [Fact]
    public void Hands_out_many_colliding_names_without_rescanning()
    {
        var names = new UniqueNames();
        var stopwatch = Stopwatch.StartNew();

        for (var i = 0; i < 100_000; i++)
            names.Take("r_has_part");

        stopwatch.Stop();

        names.Contains("r_has_part_100000").ShouldBeTrue();
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Never_starts_an_identifier_with_a_digit()
    {
        SqlNaming.Column("https://example.org/p/2ndFloorArea", null).ShouldStartWith("p_", Case.Sensitive);
    }

    [Fact]
    public void Keeps_identifiers_within_what_postgres_stores()
    {
        var long_ = "https://example.org/class/" + new string('a', 200);

        SqlNaming.ClassificationView(long_).Length.ShouldBeLessThanOrEqualTo(63);
    }
}
