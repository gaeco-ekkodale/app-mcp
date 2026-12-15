// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <inheritdoc />
public class ArcadeGraphStore : IGraphStore
{
    private const string VertexType = "Node";

    /// <summary>Statements per request: one round trip instead of one per node or edge.</summary>
    private const int ScriptSize = 200;

    private readonly HttpClient _client;
    private readonly ArcadeDbOptions _options;
    private readonly ILogger<ArcadeGraphStore> _logger;

    /// <summary>Creates the store.</summary>
    /// <param name="client">An HTTP client; its base address and credentials are set here.</param>
    /// <param name="options">Where ArcadeDB is and how to log in.</param>
    /// <param name="logger">Log.</param>
    public ArcadeGraphStore(
        HttpClient client,
        IOptions<ArcadeDbOptions> options,
        ILogger<ArcadeGraphStore> logger)
    {
        _options = options.Value;
        _logger = logger;

        _client = client;
        _client.BaseAddress = _options.BaseAddress;
        _client.Timeout = TimeSpan.FromSeconds(_options.CommandTimeoutSeconds + 5);

        var credentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{_options.User}:{_options.Password}"));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
    }

    /// <inheritdoc />
    public async Task EnsureSchemaAsync(
        IReadOnlyCollection<string> edgeTypes, CancellationToken cancellationToken = default)
    {
        await CommandAsync("sql", $"CREATE VERTEX TYPE {VertexType} IF NOT EXISTS", null, cancellationToken);

        // IF NOT EXISTS goes before the type, not after it. ArcadeDB rejects the other order, and
        // the failure is worth spelling out because of what it drags down with it: no property
        // means no index, no index means UPSERT is refused ("Upsert must involve an index"), and
        // the ingest then writes a second vertex for every event instead of failing loudly.
        await CommandAsync("sql",
            $"CREATE PROPERTY {VertexType}.Id IF NOT EXISTS STRING", null, cancellationToken);
        await CommandAsync("sql",
            $"CREATE PROPERTY {VertexType}.ClassificationIdentifier IF NOT EXISTS STRING", null, cancellationToken);

        // Unique, because the identity of a node is its GUID: a second vertex for the same GUID
        // would silently split the topology in two. It is also what UPSERT resolves against.
        await CommandAsync("sql",
            $"CREATE INDEX IF NOT EXISTS ON {VertexType} (Id) UNIQUE", null, cancellationToken);
        await CommandAsync("sql",
            $"CREATE INDEX IF NOT EXISTS ON {VertexType} (ClassificationIdentifier) NOTUNIQUE", null, cancellationToken);

        foreach (var edgeType in edgeTypes.Where(IsPlainIdentifier).Distinct(StringComparer.Ordinal))
            await CommandAsync("sql", $"CREATE EDGE TYPE {edgeType} IF NOT EXISTS", null, cancellationToken);

        _logger.LogInformation("Graph schema ready with {Count} edge types.", edgeTypes.Count);
    }

    /// <inheritdoc />
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        // Created first, because this runs on a database that may never have been written to and
        // ArcadeDB will not delete from a type it does not have. Idempotent, and EnsureSchemaAsync
        // makes the same call a moment later.
        await CommandAsync("sql", $"CREATE VERTEX TYPE {VertexType} IF NOT EXISTS", null, cancellationToken);

        // Deleting the vertices takes their edges with them, so there is nothing to delete
        // separately - which matters because the edge types are not known at this point: they come
        // from an ontology that has not been read yet.
        //
        // UNSAFE is ArcadeDB's word for "outside a transaction". It is the right one for a bulk
        // delete of the whole graph: the alternative buffers every record in memory to be able to
        // roll back, and there is nothing here worth rolling back to.
        var deleted = await CommandAsync(
            "sql", $"DELETE FROM {VertexType} UNSAFE", null, cancellationToken);

        var count = deleted.Count > 0 && deleted[0].TryGetProperty("count", out var value)
            ? value.ToString()
            : "an unreported number of";

        _logger.LogWarning(
            "Graph cleared: {Count} nodes removed. It is rebuilt from the state topics.", count);
    }

    /// <inheritdoc />
    public Task UpsertNodesAsync(IReadOnlyCollection<GraphNode> nodes, CancellationToken cancellationToken = default) =>
        ScriptAsync(nodes, (node, i) =>
            ($"UPDATE {VertexType} SET Id = :i{i}, ClassificationIdentifier = :c{i} UPSERT WHERE Id = :i{i};",
             [($"i{i}", node.Id.ToString()), ($"c{i}", node.ClassificationIdentifier)]),
            cancellationToken);

    /// <inheritdoc />
    public Task DeleteNodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        ScriptAsync(ids, (id, i) =>
            ($"DELETE FROM {VertexType} WHERE Id = :i{i};", [($"i{i}", id.ToString())]),
            cancellationToken);

    /// <inheritdoc />
    public Task UpsertEdgesAsync(IReadOnlyCollection<GraphEdge> edges, CancellationToken cancellationToken = default) =>
        // IF NOT EXISTS makes the write idempotent, which it has to be: delivery is at least once
        // and the offset commit happens after the apply.
        ScriptAsync(Usable(edges), (edge, i) =>
            ($"CREATE EDGE {edge.EdgeType} FROM (SELECT FROM {VertexType} WHERE Id = :s{i}) " +
             $"TO (SELECT FROM {VertexType} WHERE Id = :o{i}) IF NOT EXISTS;",
             [($"s{i}", edge.SubjectId.ToString()), ($"o{i}", edge.ObjectId.ToString())]),
            cancellationToken);

    /// <inheritdoc />
    public Task DeleteEdgesAsync(IReadOnlyCollection<GraphEdge> edges, CancellationToken cancellationToken = default) =>
        // From the subject's outgoing edges, so the unique index on Id finds the start. The ends of
        // an edge are @out and @in; out.Id resolves to null and matches nothing.
        ScriptAsync(Usable(edges), (edge, i) =>
            ($"DELETE FROM (SELECT expand(outE('{edge.EdgeType}')) FROM {VertexType} WHERE Id = :s{i}) " +
             $"WHERE @in.Id = :o{i};",
             [($"s{i}", edge.SubjectId.ToString()), ($"o{i}", edge.ObjectId.ToString())]),
            cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> TraverseAsync(
        string cypher,
        IReadOnlyDictionary<string, object?> parameters,
        IReadOnlyCollection<string> visibleClassifications,
        int maxRows,
        CancellationToken cancellationToken = default)
    {
        // The graph holds every assigned use case and has no row level security of its own, so every
        // path the traversal matches is restricted to the caller's visible classifications.
        if (!CypherScope.TryRestrict(cypher, out var restricted, out var refusal))
            throw new ArgumentException(refusal, nameof(cypher));

        var bound = new Dictionary<string, object?>(parameters, StringComparer.Ordinal)
        {
            [CypherScope.VisibleParameter] = visibleClassifications.ToArray()
        };

        // The query endpoint rather than the command endpoint: ArcadeDB refuses anything there that
        // is not idempotent, so the model's text cannot write, whatever it says. The limit replaces
        // ArcadeDB's default of 20,000 rows, which would cut a traversal off without an error.
        var result = await PostAsync("query", "cypher", restricted, bound, maxRows, cancellationToken);

        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();

        foreach (var row in result)
        {
            // Whatever the traversal returned, only identifiers are taken out of it. Anything else
            // a caller wants about those nodes is asked of Postgres, where the policies apply.
            foreach (var property in row.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                    continue;

                if (Guid.TryParse(property.Value.GetString(), out var id) && seen.Add(id))
                    ids.Add(id);

                if (ids.Count >= maxRows)
                    return ids;
            }
        }

        return ids;
    }

    /// <summary>
    /// Sends one statement per item, <see cref="ScriptSize"/> of them per request in one transaction.
    /// </summary>
    private async Task ScriptAsync<T>(
        IReadOnlyCollection<T> items,
        Func<T, int, (string Statement, (string Name, string Value)[] Parameters)> statement,
        CancellationToken cancellationToken)
    {
        foreach (var chunk in items.Chunk(ScriptSize))
        {
            var script = new StringBuilder("BEGIN;\n");
            var parameters = new Dictionary<string, object?>();

            for (var i = 0; i < chunk.Length; i++)
            {
                var (text, values) = statement(chunk[i], i);
                script.Append(text).Append('\n');

                foreach (var (name, value) in values)
                    parameters[name] = value;
            }

            script.Append("COMMIT;");
            await CommandAsync("sqlscript", script.ToString(), parameters, cancellationToken);
        }
    }

    /// <summary>The edges whose type can go into a statement; the others are logged.</summary>
    private List<GraphEdge> Usable(IReadOnlyCollection<GraphEdge> edges)
    {
        var usable = edges.Where(e => IsPlainIdentifier(e.EdgeType)).ToList();

        foreach (var type in edges.Select(e => e.EdgeType).Where(t => !IsPlainIdentifier(t)).Distinct(StringComparer.Ordinal))
            _logger.LogWarning("Skipping edges of unusable type {EdgeType}.", type);

        return usable;
    }

    /// <summary>Sends one statement to the command endpoint of the ArcadeDB HTTP API.</summary>
    private Task<IReadOnlyList<JsonElement>> CommandAsync(
        string language,
        string command,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken cancellationToken) =>
        PostAsync("command", language, command, parameters, limit: null, cancellationToken);

    /// <summary>Sends one statement to the ArcadeDB HTTP API.</summary>
    /// <param name="endpoint"><c>command</c>, or <c>query</c> for statements that only read.</param>
    /// <param name="language">The query language.</param>
    /// <param name="command">The statement.</param>
    /// <param name="parameters">The values it refers to.</param>
    /// <param name="limit">The most rows to return, or <c>null</c> for ArcadeDB's default.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    private async Task<IReadOnlyList<JsonElement>> PostAsync(
        string endpoint,
        string language,
        string command,
        IReadOnlyDictionary<string, object?>? parameters,
        int? limit,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["language"] = language,
            ["command"] = command
        };

        if (parameters is { Count: > 0 })
            payload["params"] = parameters;

        if (limit is not null)
            payload["limit"] = limit;

        using var response = await _client.PostAsJsonAsync(
            $"api/v1/{endpoint}/{_options.Database}", payload, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"ArcadeDB refused a {language} statement ({(int)response.StatusCode}): {Shorten(body)}");

        using var document = JsonDocument.Parse(body);

        if (!document.RootElement.TryGetProperty("result", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return [];

        return rows.EnumerateArray().Select(r => r.Clone()).ToList();
    }

    /// <summary>
    /// Whether a name can go into a statement unquoted.
    /// </summary>
    /// <remarks>
    /// Edge types are minted from ontology URIs rather than typed by a caller, but they still go
    /// into the text of a command, so they are checked instead of trusted. A type that fails this
    /// is skipped with a warning; it would otherwise be a way to write a statement through the
    /// ontology.
    /// </remarks>
    private static bool IsPlainIdentifier(string value) =>
        value.Length > 0
        && char.IsLetter(value[0])
        && value.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static string Shorten(string value) =>
        value.Length <= 500 ? value : value[..500] + "...";
}
