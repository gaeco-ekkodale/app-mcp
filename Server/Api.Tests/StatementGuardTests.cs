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
/// The early sanity check on a statement.
/// </summary>
/// <remarks>
/// Worth testing, but worth being clear about what these tests prove: they prove the error message
/// arrives early and reads well. They do not prove the service is read-only - that rests on the
/// <c>mcp_reader</c> role holding no write privilege, which is checked in the integration tests
/// against a real database.
/// </remarks>
public class StatementGuardTests
{
    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("  select id from v_building")]
    [InlineData("WITH x AS (SELECT 1) SELECT * FROM x")]
    [InlineData("SELECT id FROM v_building;")]
    public void Accepts_a_single_read(string sql)
    {
        StatementGuard.IsSingleRead(sql, out var error).ShouldBeTrue(error);
    }

    [Theory]
    [InlineData("UPDATE node SET name = 'x'")]
    [InlineData("DELETE FROM node")]
    [InlineData("INSERT INTO node VALUES (1)")]
    [InlineData("DROP VIEW v_building")]
    [InlineData("CREATE TABLE t (id int)")]
    public void Rejects_anything_that_is_not_a_read(string sql)
    {
        StatementGuard.IsSingleRead(sql, out var error).ShouldBeFalse();
        error.ShouldContain("SELECT", Case.Sensitive);
    }

    [Fact]
    public void Rejects_a_second_statement()
    {
        StatementGuard.IsSingleRead("SELECT 1; DROP TABLE node", out var error).ShouldBeFalse();
        error.ShouldContain("one statement", Case.Sensitive);
    }

    /// <summary>
    /// A semicolon inside a value is a value, not the end of a statement.
    /// </summary>
    /// <remarks>
    /// The case that makes a naive check useless: rejecting this would make the guard fire on
    /// ordinary data, and a model that gets refused for writing a correct query learns to work
    /// around the tool.
    /// </remarks>
    [Fact]
    public void Does_not_mistake_a_semicolon_in_a_literal_for_a_second_statement()
    {
        StatementGuard.IsSingleRead(
            "SELECT id FROM v_address WHERE city = 'Wiesbaden; Hessen'", out var error)
            .ShouldBeTrue(error);
    }

    [Fact]
    public void Does_not_mistake_a_semicolon_in_a_comment_for_a_second_statement()
    {
        StatementGuard.IsSingleRead(
            "SELECT id FROM v_address -- careful; here\n", out var error)
            .ShouldBeTrue(error);
    }

    [Fact]
    public void Handles_an_escaped_quote_inside_a_literal()
    {
        StatementGuard.IsSingleRead(
            "SELECT id FROM v_building WHERE name = 'O''Brien House'", out var error)
            .ShouldBeTrue(error);
    }

    [Fact]
    public void Rejects_an_empty_query()
    {
        StatementGuard.IsSingleRead("   ", out var error).ShouldBeFalse();
        error.ShouldContain("empty", Case.Sensitive);
    }
}
