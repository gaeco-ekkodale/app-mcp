// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Options;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Shouldly;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// The graph store against a real ArcadeDB.
/// </summary>
/// <remarks>
/// These exist because the schema statements were wrong and nothing noticed. <c>CREATE PROPERTY
/// … STRING IF NOT EXISTS</c> is a syntax error in ArcadeDB - the clause goes before the type - and
/// the consequence was not a loud failure but a quiet one: no property, so no index, so every
/// UPSERT refused for want of one. A unit test with a mocked HTTP client would have been perfectly
/// happy with all of it.
/// <para/>
/// Point <c>MCP_TEST_ARCADEDB</c> at a server to run them:
/// <code>
/// docker run --rm -d -p 32480:2480 `
///   -e JAVA_OPTS="-Darcadedb.server.rootPassword=probe12345 -Darcadedb.server.defaultDatabases=probe[root:probe12345:admin]" `
///   arcadedata/arcadedb:26.12.1
/// $env:MCP_TEST_ARCADEDB = "Host=localhost;Port=32480;Database=probe;User=root;Password=probe12345"
/// </code>
/// </remarks>
public class ArcadeGraphStoreTests
{
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string Secret = "https://ibpdi.datacat.org/class/Secret";

    private static readonly string[] Everything = [Building, Address];

    private static ArcadeDbOptions? Configured()
    {
        var raw = Environment.GetEnvironmentVariable("MCP_TEST_ARCADEDB");

        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);

        return new ArcadeDbOptions
        {
            Host = parts.GetValueOrDefault("Host", "localhost"),
            Port = int.Parse(parts.GetValueOrDefault("Port", "2480")),
            Database = parts.GetValueOrDefault("Database", "probe"),
            User = parts.GetValueOrDefault("User", "root"),
            Password = parts.GetValueOrDefault("Password", string.Empty)
        };
    }

    private static ArcadeGraphStore Store(ArcadeDbOptions options) =>
        new(new HttpClient(),
            new OptionsWrapper<ArcadeDbOptions>(options),
            NullLogger<ArcadeGraphStore>.Instance);

    /// <summary>
    /// The schema statements are accepted, and accepted twice.
    /// </summary>
    /// <remarks>
    /// Twice matters: this runs on every ontology change, so a statement that only works against an
    /// empty database would break the second deployment rather than the first.
    /// </remarks>
    [Fact]
    public async Task Creates_its_schema_and_survives_doing_it_again()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);

        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Writing the same node twice leaves one node.
    /// </summary>
    /// <remarks>
    /// Delivery is at least once and the offset commit is a separate step from the apply, so this
    /// is the ordinary case rather than an edge case. It only holds because the unique index on Id
    /// exists - which is what the broken schema statement silently removed.
    /// </remarks>
    [Fact]
    public async Task Upserting_a_node_twice_creates_it_once()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var id = Guid.NewGuid();

        await store.UpsertNodesAsync([new GraphNode(id, Building)], TestContext.Current.CancellationToken);
        await store.UpsertNodesAsync([new GraphNode(id, Building)], TestContext.Current.CancellationToken);

        var found = await store.TraverseAsync(
            "MATCH (n:Node) WHERE n.Id = $id RETURN n.Id AS id",
            new Dictionary<string, object?> { ["id"] = id.ToString() },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldHaveSingleItem().ShouldBe(id);

        await store.DeleteNodesAsync([id], TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A traversal against the direction the edge was modelled in, starting from a list.
    /// </summary>
    /// <remarks>
    /// The shape the tool description gives for every handle-driven step: the identifiers are bound
    /// as a parameter rather than written into the query text, and unwound so that each one is an
    /// index lookup. If ArcadeDB could not bind a list here, handles would have to be inlined as
    /// literals and the whole arrangement would be a string-building exercise.
    /// </remarks>
    [Fact]
    public async Task Traverses_backwards_from_a_list_of_ids()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var building = Guid.NewGuid();
        var address = Guid.NewGuid();

        await store.UpsertNodesAsync([new GraphNode(building, Building)], TestContext.Current.CancellationToken);
        await store.UpsertNodesAsync([new GraphNode(address, Address)], TestContext.Current.CancellationToken);
        await store.UpsertEdgesAsync([new GraphEdge(building, "hasAddress", address)], TestContext.Current.CancellationToken);

        var found = await store.TraverseAsync(
            "UNWIND $A AS x MATCH (a:Node {Id: x})<-[:hasAddress]-(b:Node) RETURN DISTINCT b.Id AS id",
            new Dictionary<string, object?> { ["A"] = new[] { address.ToString() } },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldContain(building);

        await store.DeleteNodesAsync([building], TestContext.Current.CancellationToken);
        await store.DeleteNodesAsync([address], TestContext.Current.CancellationToken);
    }

    /// <summary>A traversal of unknown depth, which is the reason this store is in the service.</summary>
    [Fact]
    public async Task Traverses_a_depth_it_was_not_told_in_advance()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        await store.UpsertNodesAsync([new GraphNode(a, Building)], TestContext.Current.CancellationToken);
        await store.UpsertNodesAsync([new GraphNode(b, Building)], TestContext.Current.CancellationToken);
        await store.UpsertNodesAsync([new GraphNode(c, Address)], TestContext.Current.CancellationToken);
        await store.UpsertEdgesAsync([new GraphEdge(a, "hasAddress", b)], TestContext.Current.CancellationToken);
        await store.UpsertEdgesAsync([new GraphEdge(b, "hasAddress", c)], TestContext.Current.CancellationToken);

        var found = await store.TraverseAsync(
            "MATCH (n:Node)-[*1..5]->(d:Node) WHERE n.Id = $id RETURN d.Id AS id",
            new Dictionary<string, object?> { ["id"] = a.ToString() },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldContain(b);
        found.ShouldContain(c);

        await store.DeleteNodesAsync([a], TestContext.Current.CancellationToken);
        await store.DeleteNodesAsync([b], TestContext.Current.CancellationToken);
        await store.DeleteNodesAsync([c], TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// An edge type that is not a plain identifier is skipped, not interpolated.
    /// </summary>
    /// <remarks>
    /// Edge types are minted from ontology URIs rather than typed by a caller, but they do go into
    /// the text of a command. Skipping is the safe outcome; the alternative is a way to write a
    /// statement through the ontology.
    /// </remarks>
    [Fact]
    public async Task Refuses_an_edge_type_that_is_not_a_plain_identifier()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var from = Guid.NewGuid();
        var to = Guid.NewGuid();

        await store.UpsertNodesAsync([new GraphNode(from, Building)], TestContext.Current.CancellationToken);
        await store.UpsertNodesAsync([new GraphNode(to, Address)], TestContext.Current.CancellationToken);

        // Would be a second statement if it were interpolated.
        var attempt = async () => await store.UpsertEdgesAsync([new GraphEdge(from, "hasAddress; DELETE FROM Node", to)]);

        await attempt.ShouldNotThrowAsync();

        await store.DeleteNodesAsync([from], TestContext.Current.CancellationToken);
        await store.DeleteNodesAsync([to], TestContext.Current.CancellationToken);
    }

    /// <summary>A removed edge is gone, and its nodes stay.</summary>
    [Fact]
    public async Task Deletes_an_edge()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var building = Guid.NewGuid();
        var address = Guid.NewGuid();

        await store.UpsertNodesAsync([new GraphNode(building, Building), new GraphNode(address, Address)], TestContext.Current.CancellationToken);
        await store.UpsertEdgesAsync([new GraphEdge(building, "hasAddress", address)], TestContext.Current.CancellationToken);
        await store.DeleteEdgesAsync([new GraphEdge(building, "hasAddress", address)], TestContext.Current.CancellationToken);

        var found = await store.TraverseAsync(
            "MATCH (b:Node)-[:hasAddress]->(a:Node) WHERE b.Id = $id RETURN a.Id AS id",
            new Dictionary<string, object?> { ["id"] = building.ToString() },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldBeEmpty();

        var nodes = await store.TraverseAsync(
            "MATCH (n:Node) WHERE n.Id IN $ids RETURN n.Id AS id",
            new Dictionary<string, object?> { ["ids"] = new[] { building.ToString(), address.ToString() } },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        nodes.Count.ShouldBe(2);

        await store.DeleteNodesAsync([building, address], TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A traversal that would write is refused, and nothing is written.
    /// </summary>
    /// <remarks>
    /// The text comes from the model, and the store logs in with rights to write. The restriction to
    /// visible nodes refuses every writing clause; behind it, ArcadeDB's query endpoint refuses
    /// every statement that is not idempotent.
    /// </remarks>
    [Theory]
    [InlineData("CREATE (n:Node {Id: $id}) RETURN n.Id AS id")]
    [InlineData("MERGE (n:Node {Id: $id}) RETURN n.Id AS id")]
    [InlineData("UNWIND [1] AS x CREATE (n:Node {Id: $id}) RETURN n.Id AS id")]
    [InlineData("MATCH (n:Node) WHERE n.Id = $id DETACH DELETE n")]
    [InlineData("MATCH (n:Node) WHERE n.Id = $id SET n.ClassificationIdentifier = 'x' RETURN n.Id AS id")]
    public async Task Refuses_a_traversal_that_writes(string cypher)
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var existing = Guid.NewGuid();
        var created = Guid.NewGuid();
        await store.UpsertNodesAsync([new GraphNode(existing, Building)], TestContext.Current.CancellationToken);

        var target = cypher.StartsWith("MATCH", StringComparison.Ordinal) ? existing : created;
        var parameters = new Dictionary<string, object?> { ["id"] = target.ToString() };

        var attempt = async () => await store.TraverseAsync(
            cypher, parameters, Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        await attempt.ShouldThrowAsync<ArgumentException>();

        var found = await store.TraverseAsync(
            "UNWIND $ids AS x MATCH (n:Node {Id: x}) WHERE n.ClassificationIdentifier = $c RETURN n.Id AS id",
            new Dictionary<string, object?>
            {
                ["ids"] = new[] { existing.ToString(), created.ToString() },
                ["c"] = Building
            },
            Everything, 10, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldBe([existing]);

        await store.DeleteNodesAsync([existing, created], TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A traversal neither passes through nor filters on a node the caller may not see.
    /// </summary>
    /// <remarks>
    /// Two buildings joined through a node of a classification outside the caller's rights. Before
    /// the restriction each of these found the second building, or told by its answer whether the
    /// hidden node exists.
    /// </remarks>
    [Theory]
    [InlineData("MATCH (a:Node {Id: $x})-->(:Node {ClassificationIdentifier: $secret})-->(b:Node) RETURN b.Id AS id")]
    [InlineData("MATCH (a:Node {Id: $x})-->(s:Node)-->(b:Node) RETURN b.Id AS id")]
    [InlineData("MATCH (a:Node {Id: $x})-[*1..3]->(b:Node) RETURN b.Id AS id")]
    [InlineData("MATCH (a:Node {Id: $x})-[*1..3]-(b:Node) WHERE b.Id <> $x RETURN b.Id AS id")]
    [InlineData("MATCH (b:Node {Id: $y}) OPTIONAL MATCH (b)<--(s:Node) WITH b, s WHERE s IS NOT NULL RETURN b.Id AS id")]
    [InlineData("MATCH (s:Node {ClassificationIdentifier: $secret}) RETURN s.Id AS id")]
    public async Task Does_not_traverse_through_an_invisible_node(string cypher)
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        var cancel = TestContext.Current.CancellationToken;
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: cancel);

        var a = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var b = Guid.NewGuid();

        await store.UpsertNodesAsync(
            [new GraphNode(a, Building), new GraphNode(hidden, Secret), new GraphNode(b, Building)], cancel);
        await store.UpsertEdgesAsync(
            [new GraphEdge(a, "hasAddress", hidden), new GraphEdge(hidden, "hasAddress", b)], cancel);

        try
        {
            var parameters = new Dictionary<string, object?>
            {
                ["x"] = a.ToString(),
                ["y"] = b.ToString(),
                ["secret"] = Secret
            };

            var asCaller = await store.TraverseAsync(cypher, parameters, [Building], 10, cancel);
            asCaller.ShouldBeEmpty();

            // The same traversal for a caller who may see the classification in between.
            var withRights = await store.TraverseAsync(cypher, parameters, [Building, Secret], 10, cancel);
            withRights.ShouldNotBeEmpty();
        }
        finally
        {
            await store.DeleteNodesAsync([a, hidden, b], cancel);
        }
    }

    /// <summary>A pattern outside MATCH is refused before it reaches ArcadeDB.</summary>
    [Theory]
    [InlineData("MATCH (a:Node {Id: $x}) WHERE EXISTS { MATCH (a)-->(:Node {ClassificationIdentifier: $secret}) } RETURN a.Id AS id")]
    [InlineData("MATCH (a:Node {Id: $x}) WHERE (a)-->(:Node {ClassificationIdentifier: $secret}) RETURN a.Id AS id")]
    [InlineData("MATCH (a:Node {Id: $x}) RETURN apoc.node.degree(a) AS d")]
    public async Task Refuses_a_traversal_outside_match(string cypher)
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        var parameters = new Dictionary<string, object?> { ["x"] = Guid.NewGuid().ToString(), ["secret"] = Secret };

        var attempt = async () => await store.TraverseAsync(
            cypher, parameters, [Building], 10, TestContext.Current.CancellationToken);

        await attempt.ShouldThrowAsync<ArgumentException>();
    }

    /// <summary>
    /// A traversal returns as many identifiers as it is asked for, not ArcadeDB's default of 20,000.
    /// </summary>
    [Fact]
    public async Task Returns_more_rows_than_arcadedb_does_by_default()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);

        var found = await store.TraverseAsync(
            "UNWIND range(1, 20500) AS i RETURN randomUUID() AS id",
            new Dictionary<string, object?>(),
            Everything, 30_000, cancellationToken: TestContext.Current.CancellationToken);

        found.Count.ShouldBe(20_500);
    }

    /// <summary>More items than fit into one request are all written.</summary>
    [Fact]
    public async Task Writes_more_edges_than_one_request_holds()
    {
        var options = Configured();
        Assert.SkipWhen(options is null, "Set MCP_TEST_ARCADEDB to run this.");

        var store = Store(options!);
        await store.EnsureSchemaAsync(["hasAddress"], cancellationToken: TestContext.Current.CancellationToken);

        var building = Guid.NewGuid();
        var addresses = Enumerable.Range(0, 450).Select(_ => Guid.NewGuid()).ToList();

        await store.UpsertNodesAsync(
            [new GraphNode(building, Building), .. addresses.Select(a => new GraphNode(a, Address))],
            TestContext.Current.CancellationToken);
        await store.UpsertEdgesAsync(
            [.. addresses.Select(a => new GraphEdge(building, "hasAddress", a))], TestContext.Current.CancellationToken);

        var found = await store.TraverseAsync(
            "MATCH (b:Node)-[:hasAddress]->(a:Node) WHERE b.Id = $id RETURN a.Id AS id",
            new Dictionary<string, object?> { ["id"] = building.ToString() },
            Everything, 1000, cancellationToken: TestContext.Current.CancellationToken);

        found.ShouldBe(addresses, ignoreOrder: true);

        await store.DeleteNodesAsync([building, .. addresses], TestContext.Current.CancellationToken);
    }
}
