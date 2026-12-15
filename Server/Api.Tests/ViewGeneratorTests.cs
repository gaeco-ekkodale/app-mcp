// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// The DDL behind the views a model writes its queries against.
/// </summary>
public class ViewGeneratorTests
{
    private static readonly Classification Building = new()
    {
        Identifier = "https://ibpdi.datacat.org/class/Building",
        DisplayName = "Building",
        ViewName = "v_building",
        Properties =
        [
            new ClassificationProperty
            {
                ClassificationIdentifier = "https://ibpdi.datacat.org/class/Building",
                PropertyIdentifier = "https://ibpdi.datacat.org/property/GrossFloorArea",
                DisplayName = "Gross Floor Area",
                ColumnName = "gross_floor_area",
                DataType = "numeric"
            },
            new ClassificationProperty
            {
                ClassificationIdentifier = "https://ibpdi.datacat.org/class/Building",
                PropertyIdentifier = "https://ibpdi.datacat.org/property/Description",
                DisplayName = "Description",
                ColumnName = "description",
                DataType = "text"
            }
        ]
    };

    private static readonly OntologyRelation HasAddress = new()
    {
        PropertyUri = "https://ibpdi.datacat.org/property/hasAddress",
        DomainUri = "https://ibpdi.datacat.org/class/Building",
        RangeUri = "https://ibpdi.datacat.org/class/Address",
        ViewName = "r_has_address",
        EdgeType = "hasAddress",
        SubjectColumn = "building_id",
        ObjectColumn = "address_id"
    };

    private static ViewGenerator Generator() => new(null!, NullLogger<ViewGenerator>.Instance);

    private static string Ddl(IReadOnlyList<Classification> classifications, IReadOnlyList<OntologyRelation> relations) =>
        string.Join('\n', Generator().BuildStatements(classifications, relations));

    /// <summary>
    /// Each view is its own command, so the size of one command does not grow with the catalogue.
    /// </summary>
    [Fact]
    public void Emits_one_command_per_view()
    {
        var site = new Classification
        {
            Identifier = "https://ibpdi.datacat.org/class/Site",
            DisplayName = "Site",
            ViewName = "v_site",
            Properties = []
        };
        var sameView = new OntologyRelation
        {
            PropertyUri = HasAddress.PropertyUri,
            DomainUri = "https://ibpdi.datacat.org/class/Site",
            RangeUri = HasAddress.RangeUri,
            ViewName = HasAddress.ViewName,
            EdgeType = HasAddress.EdgeType,
            SubjectColumn = HasAddress.SubjectColumn,
            ObjectColumn = HasAddress.ObjectColumn
        };

        var statements = Generator().BuildStatements([Building, site], [HasAddress, sameView]).ToList();

        statements.Select(s => s.Split("CREATE VIEW ")[1].Split(' ')[0])
            .ShouldBe(["v_node", "v_property", "v_building", "v_site", "r_has_address"]);
        statements.ShouldAllBe(s => s.Split("CREATE VIEW ", StringSplitOptions.None).Length == 2);
    }

    /// <summary>
    /// The one word the whole rights model depends on.
    /// </summary>
    /// <remarks>
    /// Without <c>security_invoker</c> a view runs with the privileges of its owner and the
    /// policies underneath do not apply at all - the service would answer every question, and some
    /// of them with data the caller may not see. Nothing else in the test suite would notice.
    /// </remarks>
    [Fact]
    public void Every_generated_view_runs_as_the_caller()
    {
        var ddl = Ddl([Building], [HasAddress]);

        ddl.ShouldContain("CREATE VIEW v_building WITH (security_invoker = true)", Case.Sensitive);
        ddl.ShouldContain("CREATE VIEW r_has_address WITH (security_invoker = true)", Case.Sensitive);
    }

    /// <summary>
    /// The reader has no default privileges, so every generated view brings its own grant.
    /// </summary>
    [Fact]
    public void Every_generated_view_is_granted_to_the_reader()
    {
        var ddl = Ddl([Building], [HasAddress]);

        foreach (var view in new[] { "v_node", "v_property", "v_building", "r_has_address" })
            ddl.ShouldContain($"GRANT SELECT ON {view} TO mcp_reader;", Case.Sensitive);
    }

    /// <summary>
    /// The cast is what lets a comparison on a number mean what it says - and it has to be the
    /// forgiving one. A bare cast makes the first non-conforming value take the whole view down;
    /// the mcp_try functions turn it into a NULL in that one cell instead.
    /// </summary>
    [Fact]
    public void Casts_a_numeric_property_through_the_forgiving_function()
    {
        var ddl = Ddl([Building], []);

        ddl.ShouldContain("mcp_try_numeric(", Case.Sensitive);
        ddl.ShouldContain("AS gross_floor_area", Case.Sensitive);
        ddl.ShouldNotContain("::numeric", Case.Sensitive, "a bare cast fails the whole view on one bad value");
    }

    /// <summary>
    /// The entry point for "where does this name live?" questions: one view over every node.
    /// </summary>
    [Fact]
    public void Emits_the_node_index_view_alongside_the_classifications()
    {
        var ddl = Ddl([Building], []);

        ddl.ShouldContain("CREATE VIEW v_node WITH (security_invoker = true)", Case.Sensitive);
        ddl.ShouldContain("c.view_name", Case.Sensitive);
    }

    [Fact]
    public void Emits_no_node_index_view_for_an_empty_catalogue()
    {
        Ddl([], []).ShouldNotContain("v_node", Case.Sensitive);
    }

    /// <summary>
    /// The other index: the filled properties of a node, one per row, without the wide view.
    /// </summary>
    [Fact]
    public void Emits_the_property_index_view_alongside_the_classifications()
    {
        var ddl = Ddl([Building], []);

        ddl.ShouldContain("CREATE VIEW v_property WITH (security_invoker = true)", Case.Sensitive);
        ddl.ShouldContain("cp.column_name", Case.Sensitive);
    }

    [Fact]
    public void Leaves_a_text_property_uncast()
    {
        var ddl = Ddl([Building], []);

        var descriptionLine = ddl.Split('\n').First(l => l.Contains("AS description"));
        descriptionLine.ShouldNotContain("::", Case.Sensitive);
    }

    [Fact]
    public void Pivots_the_property_rows_into_columns_of_one_classification()
    {
        var ddl = Ddl([Building], []);

        ddl.ShouldContain("FROM node n", Case.Sensitive);
        ddl.ShouldContain("LEFT JOIN LATERAL (SELECT jsonb_object_agg(np.property_identifier, np.value) AS v", Case.Sensitive);
        ddl.ShouldContain("WHERE np.node_id = n.id) p ON true", Case.Sensitive);
        ddl.ShouldContain("WHERE n.classification_identifier = 'https://ibpdi.datacat.org/class/Building'", Case.Sensitive);
        ddl.ShouldNotContain("GROUP BY", Case.Sensitive, "a filter on a column must not become a HAVING after the aggregate");
    }

    /// <summary>
    /// A relation view names both ends, which is what stops a model joining the wrong way round.
    /// </summary>
    [Fact]
    public void Names_both_ends_of_a_relation()
    {
        var ddl = Ddl([], [HasAddress]);

        ddl.ShouldContain("SELECT subject_id AS building_id", Case.Sensitive);
        ddl.ShouldContain("object_id  AS address_id", Case.Sensitive);
        ddl.ShouldContain("WHERE property_uri = 'https://ibpdi.datacat.org/property/hasAddress'", Case.Sensitive);
    }

    [Fact]
    public void Replaces_a_view_rather_than_failing_on_it()
    {
        var ddl = Ddl([Building], []);

        ddl.ShouldContain("DROP VIEW IF EXISTS v_building CASCADE;", Case.Sensitive);
    }

    /// <summary>
    /// A URI is not a caller's input, but it still goes into the text of a view definition.
    /// </summary>
    [Fact]
    public void Doubles_a_quote_inside_an_identifier()
    {
        var awkward = new Classification
        {
            Identifier = "https://example.org/class/O'Brien",
            DisplayName = "Awkward",
            ViewName = "v_awkward",
            Properties = []
        };

        var ddl = Ddl([awkward], []);

        ddl.ShouldContain("'https://example.org/class/O''Brien'", Case.Sensitive);
    }

    [Fact]
    public void Produces_nothing_when_the_catalogue_is_empty()
    {
        Generator().BuildStatements([], []).ShouldBeEmpty();
    }
}
