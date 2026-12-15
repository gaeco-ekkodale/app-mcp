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

public class CypherScopeTests
{
    private static string Restrict(string cypher)
    {
        CypherScope.TryRestrict(cypher, out var restricted, out var error).ShouldBeTrue(error);
        return restricted;
    }

    private static string Node(string variable) => $"{variable}.ClassificationIdentifier IN $gaeco_visible";

    private static string Path(string path) =>
        $"all(gaeco_x IN nodes({path}) WHERE gaeco_x.ClassificationIdentifier IN $gaeco_visible)";

    [Fact]
    public void Restricts_every_node_of_a_fixed_pattern()
    {
        var restricted = Restrict(
            "UNWIND $A AS x MATCH (a:Node {Id: x})<-[:hasAddress]-(b:Node) RETURN DISTINCT b.Id");

        restricted.ShouldBe(
            "UNWIND $A AS x MATCH (a:Node {Id: x})<-[:hasAddress]-(b:Node) " +
            $"WHERE {Node("a")} AND {Node("b")} RETURN DISTINCT b.Id");
    }

    [Fact]
    public void Names_anonymous_nodes()
    {
        Restrict("MATCH (a:Node {Id: $x})-->(:Node {ClassificationIdentifier: 'S'})-[r:t|u]->() RETURN a.Id")
            .ShouldBe(
                "MATCH (a:Node {Id: $x})-->(gaeco_n1:Node {ClassificationIdentifier: 'S'})-[r:t|u]->(gaeco_n2) " +
                $"WHERE {Node("a")} AND {Node("gaeco_n1")} AND {Node("gaeco_n2")} RETURN a.Id");
    }

    /// <summary>The nodes inside a variable length have no name; the whole path is checked.</summary>
    [Theory]
    [InlineData("-[*1..5]->")]
    [InlineData("-[:hasAddress*]->")]
    [InlineData("-[r:t {w: 1} *2]->")]
    [InlineData("-[r WHERE r.w > 1]->")]
    public void Checks_the_whole_path_of_anything_but_a_single_hop(string relationship)
    {
        var restricted = Restrict($"MATCH (n:Node){relationship}(d:Node) WHERE n.Id = $id OR true RETURN d.Id");

        restricted.ShouldBe(
            $"MATCH gaeco_p1 = (n:Node){relationship}(d:Node) WHERE {Path("gaeco_p1")} AND ( n.Id = $id OR true) RETURN d.Id");
    }

    [Fact]
    public void Uses_a_path_name_the_caller_gave()
    {
        Restrict("MATCH p = (a:Node)-[*]->(b:Node) RETURN b.Id")
            .ShouldBe($"MATCH p = (a:Node)-[*]->(b:Node) WHERE {Path("p")} RETURN b.Id");
    }

    [Fact]
    public void Restricts_every_part_and_every_match()
    {
        var restricted = Restrict(
            "MATCH (a:Node {Id: $x}), (b:Node)<-[*2]-(c) WITH a, c " +
            "OPTIONAL MATCH (c)-[r]-(d:Node) WHERE d.Id STARTS WITH 'f' RETURN d.Id;");

        restricted.ShouldBe(
            "MATCH (a:Node {Id: $x}), gaeco_p1 = (b:Node)<-[*2]-(c) " +
            $"WHERE {Node("a")} AND {Path("gaeco_p1")} WITH a, c " +
            $"OPTIONAL MATCH (c)-[r]-(d:Node) WHERE {Node("c")} AND {Node("d")} AND ( d.Id STARTS WITH 'f') RETURN d.Id");
    }

    [Theory]
    [InlineData("UNWIND range(1, 20500) AS i RETURN randomUUID() AS id")]
    [InlineData("MATCH (n:Node) RETURN n {.Id, .ClassificationIdentifier} AS m, count(*) AS c")]
    [InlineData("MATCH (n:Node) WHERE n.Id IN ['a;b', \"(x)-->(y)\"] RETURN n.Id // MATCH (s)-->(t)")]
    [InlineData("MATCH (n:Node) WITH n.Id AS id WHERE id ENDS WITH 'x' RETURN id")]
    public void Accepts_ordinary_reads(string cypher)
    {
        CypherScope.TryRestrict(cypher, out _, out var error).ShouldBeTrue(error);
    }

    /// <summary>
    /// Everything that reaches the graph other than through MATCH, or that the rewrite cannot see.
    /// </summary>
    [Theory]
    [InlineData("MATCH (a:Node {Id: $x}) WHERE (a)-->(:Node {ClassificationIdentifier: 'S'}) RETURN a.Id")]
    [InlineData("MATCH (a:Node) WHERE NOT (a)<-[:hasAddress]-() RETURN a.Id")]
    [InlineData("MATCH (a:Node) WHERE EXISTS { MATCH (a)-->(s) } RETURN a.Id")]
    [InlineData("MATCH (a:Node) WHERE exists((a)-->()) RETURN a.Id")]
    [InlineData("MATCH (a:Node) RETURN COUNT { (a)-->() } AS c")]
    [InlineData("MATCH (a:Node) RETURN COUNT { (n:Node {ClassificationIdentifier: 'S'}) } AS c")]
    [InlineData("MATCH (a:Node) RETURN [(a)-->(s) | s.Id] AS l")]
    [InlineData("MATCH (a:Node) RETURN [p = (a)-->(s) | s.Id] AS l")]
    [InlineData("MATCH (a:Node) RETURN size((:Node {ClassificationIdentifier: 'S'})) AS c")]
    [InlineData("MATCH (a:Node) RETURN apoc.node.degree(a) AS d")]
    [InlineData("MATCH (a:Node) RETURN apoc . node . with(a) AS d")]
    [InlineData("MATCH (a:Node) RETURN `apoc.node.degree`(a) AS d")]
    [InlineData("MATCH (a:Node) RETURN degree(a) AS d")]
    [InlineData("CALL db.labels()")]
    [InlineData("MATCH (a:Node) CALL { WITH a MATCH (a)-->(b) RETURN b } RETURN b.Id")]
    [InlineData("MATCH p = shortestPath((a:Node)-[*]-(b:Node)) RETURN b.Id")]
    [InlineData("MATCH (a:Node)-[*1..2]->+(b:Node) RETURN b.Id")]
    [InlineData("MATCH (a:Node) ((x)-->(y)){1,2} (b:Node) RETURN b.Id")]
    [InlineData("MATCH ANY SHORTEST (a:Node)-->(b:Node) RETURN b.Id")]
    [InlineData("MATCH (a:Node)\u2013>(b:Node) RETURN b.Id")]
    [InlineData("MATCH (a:Node) /* \u2028 */ RETURN a.Id")]
    [InlineData("MATCH (a:Node) RETURN a.Id; MATCH (b:Node) RETURN b.Id")]
    [InlineData("MATCH (gaeco_p1:Node) RETURN gaeco_p1.Id")]
    [InlineData("MATCH (a:Node) USING INDEX a:Node(Id) RETURN a.Id")]
    [InlineData("MATCH (n:Node) SET n.Id = 'x' RETURN n.Id")]
    [InlineData("CREATE (n:Node {Id: $id}) RETURN n.Id")]
    [InlineData("MATCH (a:Node) RETURN 'unclosed")]
    [InlineData("")]
    public void Refuses_what_it_cannot_restrict(string cypher)
    {
        CypherScope.TryRestrict(cypher, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNullOrWhiteSpace();
    }
}
