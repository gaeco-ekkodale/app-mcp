// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Query;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// Resolving the placeholders a model writes into the tables they stand for.
/// </summary>
public class HandleReferenceTests
{
    private static readonly IReadOnlyDictionary<string, Handle> Open =
        new Dictionary<string, Handle>(StringComparer.Ordinal)
        {
            ["A"] = new("A", "h_a", 48, DateTimeOffset.UtcNow),
            ["B"] = new("B", "h_b", 46, DateTimeOffset.UtcNow)
        };

    [Fact]
    public void Substitutes_an_open_handle()
    {
        HandleReference.TryResolve(
            "SELECT id, name FROM v_building WHERE id IN $A", Open, out var sql, out var error)
            .ShouldBeTrue(error);

        sql.ShouldBe("SELECT id, name FROM v_building WHERE id IN (SELECT * FROM h_a)");
    }

    [Fact]
    public void Substitutes_every_handle_in_one_statement()
    {
        HandleReference.TryResolve(
            "SELECT * FROM v_building WHERE id IN $A OR id IN $B", Open, out var sql, out _)
            .ShouldBeTrue();

        sql.ShouldContain("h_a", Case.Sensitive);
        sql.ShouldContain("h_b", Case.Sensitive);
    }

    /// <summary>
    /// An unknown name is refused, and nothing of it reaches the statement.
    /// </summary>
    /// <remarks>
    /// The security-relevant case: a placeholder is only ever replaced by a table this server
    /// minted. If a model invents one, the query does not run at all.
    /// </remarks>
    [Fact]
    public void Refuses_a_handle_it_did_not_mint()
    {
        HandleReference.TryResolve(
            "SELECT * FROM v_building WHERE id IN $Z", Open, out _, out var error)
            .ShouldBeFalse();

        error.ShouldContain("$Z", Case.Sensitive);
    }

    [Fact]
    public void Says_what_is_open_when_a_name_is_wrong()
    {
        HandleReference.TryResolve("SELECT $Q", Open, out _, out var error).ShouldBeFalse();

        error.ShouldContain("A", Case.Sensitive);
        error.ShouldContain("B", Case.Sensitive);
    }

    [Fact]
    public void Says_so_when_nothing_is_open()
    {
        HandleReference.TryResolve(
            "SELECT $A", new Dictionary<string, Handle>(), out _, out var error)
            .ShouldBeFalse();

        error.ShouldContain("none are open", Case.Sensitive);
    }

    [Fact]
    public void Leaves_a_statement_without_placeholders_alone()
    {
        const string original = "SELECT count(*) FROM v_building";

        HandleReference.TryResolve(original, Open, out var sql, out _).ShouldBeTrue();
        sql.ShouldBe(original);
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("Addresses1", true)]
    [InlineData("1A", false)]
    [InlineData("a-b", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void Only_accepts_names_that_are_safe_as_a_table_name(string name, bool expected)
    {
        HandleReference.IsValidName(name).ShouldBe(expected);
    }
}
