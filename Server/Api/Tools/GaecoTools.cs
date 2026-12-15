// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel;
using System.Globalization;

using Gaeco.Mcp.Api.Auth;
using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Infrastructure;

using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Gaeco.Mcp.Api.Tools;

/// <summary>
/// The four tools this server offers.
/// </summary>
/// <remarks>
/// Four, and no convenience wrappers around them. A <c>search_nodes</c> or a <c>get_node</c> would
/// be a query with the query taken away: the model would have to phrase the same intent through a
/// narrower opening, and would lose the ability to aggregate, join or filter on anything the
/// wrapper did not anticipate.
/// <para/>
/// Every one of them reads. There is no tool here that writes, and the login they run under holds
/// no privilege to write even if there were.
/// </remarks>
[McpServerToolType]
public class GaecoTools(
    IQueryService queryService,
    ICallerContextFactory callerContextFactory,
    IAssignedUseCases assignedUseCases,
    ILogger<GaecoTools> logger)
{
    /// <summary>
    /// Lists the use cases the caller may work in - assigned to this service and covered by the
    /// caller's rights - and fixes the choice for the session.
    /// </summary>
    /// <param name="useCase">The use case to work in, when the caller already knows which.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [McpServerTool(Name = "list_use_cases", ReadOnly = true, Title = "List use cases")]
    [Description(
        "Lists the use cases you may work in, and chooses one for this conversation. Only the use " +
        "cases assigned to this server and covered by your rights are listed or accepted. A use case is " +
        "a lens on the same data: it decides which classifications and which properties you can " +
        "see at all. Call this first. If only one is available it is chosen for you. Pass useCase " +
        "to switch later - the choice holds until you do.")]
    public async Task<UseCaseListResult> ListUseCases(
        [Description("The use case to work in. Omit to see what is available.")] string? useCase = null,
        CancellationToken cancellationToken = default)
    {
        var caller = await callerContextFactory.CurrentAsync(cancellationToken);
        var available = await queryService.ListUseCasesAsync(caller, cancellationToken);

        if (available.Count == 0)
            return new UseCaseListResult([], null, Empty(assignedUseCases.Current));

        if (useCase is not null)
        {
            if (!Guid.TryParse(useCase, out var requested) || available.All(u => u.Id != requested))
            {
                var reason = requested == Guid.Empty ? null : assignedUseCases.Current.Refusal(requested);
                throw new ArgumentException(
                    (reason ?? $"'{useCase}' is not a use case you may work in.") +
                    " Available: " + string.Join(", ", available.Select(Describe)), nameof(useCase));
            }

            callerContextFactory.ChooseUseCase(caller.SessionId, requested);
            logger.LogInformation("Session {Session} chose use case {UseCase}.", caller.SessionId, requested);

            return new UseCaseListResult(available, requested, Note(available.Count));
        }

        // One use case is not a choice, so it is not presented as one. It costs a round trip and
        // gives the model something to get wrong.
        if (available.Count == 1)
        {
            callerContextFactory.ChooseUseCase(caller.SessionId, available[0].Id);
            return new UseCaseListResult(available, available[0].Id, Note(1));
        }

        // The choice counts only while its use case is available.
        var chosen = available.Any(u => u.Id == caller.UseCaseId) ? caller.UseCaseId : null;
        return new UseCaseListResult(available, chosen, Note(available.Count));

        static string Note(int count) => count == 1
            ? "Only one use case is available, so it has been chosen. Call describe_schema next."
            : "Call list_use_cases again with the one you want, then describe_schema. Pass the id, "
              + "and put the name in front of the person you are asking - the id means nothing to them.";

        static string Empty(AssignedUseCaseState assigned) =>
            !assigned.Listed ? AssignedUseCaseState.StillListing
            : assigned.UseCases.Count == 0
                ? "No use case is assigned to this server, so there is nothing to query. The platform " +
                  "admin assigns use cases to apps in PlatformConfig - not something to work around."
                : "You have no rights in any use case assigned to this server, so there is nothing to query. " +
                  "This is a question for whoever administers access rights, not something to work around.";

        // The name is what a person recognises; the id is what the tool takes. Both, in that order.
        static string Describe(UseCaseSummary useCase) =>
            useCase.Name is null ? useCase.Id.ToString() : $"{useCase.Name} ({useCase.Id})";
    }

    /// <summary>Describes what the caller may query, in the names they have to type.</summary>
    /// <param name="views">The views whose columns to list. Omit for the index alone.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [McpServerTool(Name = "describe_schema", ReadOnly = true, Title = "Describe the schema")]
    [Description(
        "Returns the views and relations you may query, already reduced to your rights under the " +
        "chosen use case. 'withheld' names what exists beyond those rights: a question about one " +
        "of those is answered with 'your rights do not cover that', not with 'that does not exist'. " +
        "Relations come in two forms - a view to join in query_properties, and an edge type to " +
        "traverse in query_graph. " +
        "Called without arguments it lists the views and how many columns each has, but not the " +
        "columns: one IFC view carries over two hundred, and all of them at once is more text " +
        "than the answer is worth. Call it again with the two or three views your query needs " +
        "and those come back in full, typed, so comparisons on numbers and dates mean what they " +
        "say.")]
    public async Task<SchemaResult> DescribeSchema(
        [Description("View names to list the columns of, for example ['v_building', 'v_address'].")]
        string[]? views = null,
        CancellationToken cancellationToken = default)
    {
        var caller = await callerContextFactory.CurrentAsync(cancellationToken);
        var schema = await queryService.DescribeSchemaAsync(caller, views ?? [], cancellationToken);

        return new SchemaResult(
            schema.UseCaseId,
            schema.Classifications.Select(c => new SchemaClassification(
                c.Name,
                c.ViewName,
                c.Identifier,
                c.Description,
                c.RowCount,
                c.ColumnCount,
                c.Properties.Count == 0
                    ? null
                    : c.Properties.Select(p => new SchemaColumn(
                        p.ColumnName, p.Name, p.DataType, p.EnumValues, p.Description)).ToList()))
                .ToList(),
            schema.Relations.Select(r => new SchemaRelation(
                r.ViewName, r.EdgeType, r.SubjectColumn, r.ObjectColumn, r.From, r.To, r.Label)).ToList(),
            schema.Withheld.Count == 0 ? null : schema.Withheld,
            schema.Guidance,
            Format(schema.AsOf));
    }

    /// <summary>Runs a read against the generated views.</summary>
    /// <param name="sql">The statement.</param>
    /// <param name="into">The handle to keep the result in.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [McpServerTool(Name = "query_properties", ReadOnly = true, Title = "Query properties")]
    [Description(
        "Runs one read-only SELECT against the views describe_schema listed. This is the tool for " +
        "aggregates, filters and joins, including paths of known length: the planner may start at " +
        "whichever end of a join is smaller, which a traversal cannot. " +
        "Write $A to reuse an earlier result without listing its rows - it expands to a subquery " +
        "of everything kept under that name, so alias it like a table (FROM $A a) and, where " +
        "only ids are meant, write IN (SELECT id FROM $A a). Pass 'into' to keep this result " +
        "server-side under that name instead of returning it.")]
    public async Task<QueryToolResult> QueryProperties(
        [Description("A single SELECT (or WITH) statement against the views from describe_schema.")]
        string sql,
        [Description("A short name to keep the result under, for example 'A'. Omit to get the rows back.")]
        string? into = null,
        CancellationToken cancellationToken = default)
    {
        var caller = await callerContextFactory.CurrentAsync(cancellationToken);

        try
        {
            var result = await queryService.QueryPropertiesAsync(caller, sql, into, cancellationToken);
            return Present(result);
        }
        catch (Exception exception)
        {
            throw Explain(exception, "query_properties");
        }
    }

    /// <summary>Runs a traversal against the topology.</summary>
    /// <param name="cypher">The traversal.</param>
    /// <param name="inputs">The handles it refers to.</param>
    /// <param name="into">The handle to keep the identifiers in.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [McpServerTool(Name = "query_graph", ReadOnly = true, Title = "Traverse the graph")]
    [Description(
        "Runs one read-only Cypher traversal over the topology and returns the visible nodes it " +
        "reached: id, classification and name each. Use this when the depth is not known in " +
        "advance, or the classifications in between are not - a native traversal follows " +
        "adjacency, where SQL re-enters an index at every level. Nodes in the graph carry only " +
        "Id and ClassificationIdentifier; for their properties, resolve the ids through " +
        "query_properties. Name handles in 'inputs' to start from an earlier result - $A is " +
        "bound server-side as the list of its ids, so a step of fifty thousand costs you nothing. " +
        "Start from a handle with UNWIND $A AS x MATCH (a:Node {Id: x}): each id is then one " +
        "index lookup, while WHERE a.Id IN $A slows down with the square of the handle and " +
        "times out on large ones. Label every node :Node - an unlabelled node is a scan of " +
        "the whole graph. The traversal sees only nodes you may see. Patterns belong in MATCH " +
        "(OPTIONAL MATCH instead of a pattern in WHERE); CALL, EXISTS, COUNT {}, shortest paths, " +
        "namespaced functions and statements that write are refused.")]
    public async Task<QueryToolResult> QueryGraph(
        [Description("A Cypher MATCH returning node ids, for example: " +
                     "UNWIND $A AS x MATCH (a:Node {Id: x})<-[:hasAddress]-(b:Node) RETURN DISTINCT b.Id")]
        string cypher,
        [Description("Handle names the traversal refers to, for example ['A'].")]
        string[]? inputs = null,
        [Description("A short name to keep the resulting nodes under. Omit to get them back.")]
        string? into = null,
        CancellationToken cancellationToken = default)
    {
        var caller = await callerContextFactory.CurrentAsync(cancellationToken);

        try
        {
            var result = await queryService.QueryGraphAsync(
                caller, cypher, inputs ?? [], into, cancellationToken);

            return Present(result);
        }
        catch (Exception exception)
        {
            throw Explain(exception, "query_graph");
        }
    }

    /// <summary>
    /// Turns a failure into something the model can act on, or into a refusal that gives nothing away.
    /// </summary>
    /// <remarks>
    /// Without this the client sees "An error occurred invoking 'query_properties'", and a model
    /// told that has no move left except to send the same thing again. Told
    /// <c>column "floor_area" does not exist</c>, it fixes the query on the next turn.
    /// <para/>
    /// The exceptions whose text is written for the model - the statement guard, an unknown handle,
    /// a missing use case, a rejected statement - are passed through verbatim. Anything else is
    /// logged in full and reported as a flat refusal, because an unexpected error message is the
    /// one place where a table name the caller may not know about could escape.
    /// </remarks>
    private Exception Explain(Exception exception, string tool) => exception switch
    {
        McpException => exception,

        QueryRejectedException rejected => Rejected(rejected, tool),

        // Written in this codebase, for this reader: the statement guard, an unknown handle name,
        // a handle limit, a use case that was never chosen.
        ArgumentException argument => new McpException(WithoutParameterSuffix(argument.Message)),

        InvalidOperationException => new McpException(exception.Message),

        _ => Unexpected(exception, tool)
    };

    private Exception Rejected(QueryRejectedException rejected, string tool)
    {
        if (rejected.Reason is QueryRejection.BadStatement)
        {
            logger.LogDebug("{Tool} rejected a statement: {Message}", tool, rejected.Message);

            // Two mistakes have a better answer than "check the schema", and both involve handles:
            // a handle keeps every column of the query that filled it, so $A inside IN (...) has
            // too many columns - and because $A expands to a subquery, it needs an alias wherever
            // a FROM does. The fix is a phrase the model only has to be shown once.
            var hint =
                rejected.Message.Contains("subquery has too many columns", StringComparison.OrdinalIgnoreCase)
                    ? " - a handle keeps every column of the query that filled it. Where only the " +
                      "ids are meant, write IN (SELECT id FROM $A a)."
                : rejected.Message.Contains("subquery in FROM must have an alias", StringComparison.OrdinalIgnoreCase)
                    ? " - a handle expands to a subquery, so give it an alias: FROM $A a."
                : " - check the column and view names against describe_schema; it lists everything you may use.";

            return new McpException(rejected.Message + hint);
        }

        logger.LogWarning(
            "{Tool} rejected ({Reason}): {Detail}", tool, rejected.Reason, rejected.Detail ?? rejected.Message);

        return new McpException(rejected.Message);
    }

    /// <summary>
    /// Drops the "(Parameter 'sql')" that <see cref="ArgumentException"/> appends.
    /// </summary>
    /// <remarks>
    /// The sentence before it was written for the model to act on; the suffix is scaffolding from
    /// the exception type and means nothing to a reader who never saw the method signature.
    /// </remarks>
    private static string WithoutParameterSuffix(string message)
    {
        var marker = message.IndexOf(" (Parameter '", StringComparison.Ordinal);
        return marker < 0 ? message : message[..marker];
    }

    private Exception Unexpected(Exception exception, string tool)
    {
        logger.LogError(exception, "{Tool} failed unexpectedly.", tool);

        return new McpException(
            "The query could not be run. If it was a long one, try it in smaller steps and keep " +
            "the intermediate results in handles.");
    }

    /// <summary>
    /// Turns a result into something a model reads well.
    /// </summary>
    /// <remarks>
    /// Values are flattened to strings, numbers and booleans. Npgsql hands back provider types for
    /// some columns, and a model given a serialized range object has learned nothing it can use.
    /// </remarks>
    private static QueryToolResult Present(QueryResult result) =>
        new(
            result.Columns,
            result.Rows.Select(row => row.Select(Normalize).ToList()).ToList(),
            result.RowCount,
            result.Handle,
            result.Truncated,
            Format(result.AsOf),
            result.Withheld == 0 ? null : result.Withheld);

    internal static object? Normalize(object? value) => value switch
    {
        null => null,
        string or bool or int or long or short or double or float or decimal => value,
        Guid guid => guid.ToString(),
        DateTimeOffset offset => offset.ToString("O", CultureInfo.InvariantCulture),
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly clock => clock.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    private static string? Format(DateTimeOffset? value) =>
        value?.ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>What <c>list_use_cases</c> answers.</summary>
/// <param name="Available">The use cases the caller has rights in.</param>
/// <param name="Chosen">The one now in force for this conversation.</param>
/// <param name="Note">What to do next, in a sentence.</param>
public sealed record UseCaseListResult(
    IReadOnlyList<UseCaseSummary> Available,
    Guid? Chosen,
    string Note);

/// <summary>What <c>describe_schema</c> answers.</summary>
/// <param name="UseCase">The lens this description was built under.</param>
/// <param name="Classifications">The views and their columns.</param>
/// <param name="Relations">The relations between them.</param>
/// <param name="Withheld">
/// Classifications this use case knows but the caller's rights do not cover: names only, nothing
/// to query. Absent when the rights cover everything. A question about one of these is answered
/// with "your rights do not cover that", never with "that does not exist".
/// </param>
/// <param name="Guidance">How to choose between the two query tools for this data.</param>
/// <param name="AsOf">How current the projection behind it is.</param>
public sealed record SchemaResult(
    Guid UseCase,
    IReadOnlyList<SchemaClassification> Classifications,
    IReadOnlyList<SchemaRelation> Relations,
    IReadOnlyList<string>? Withheld,
    string Guidance,
    string? AsOf);

/// <summary>One classification, as the model sees it.</summary>
/// <param name="Name">The human name.</param>
/// <param name="View">The view to select from.</param>
/// <param name="Classification">The datacat identifier, needed for traversals.</param>
/// <param name="Description">What it is, from the guideline.</param>
/// <param name="Rows">Roughly how many there are, so a filter can be judged for selectivity.</param>
/// <param name="ColumnCount">How many columns the caller may read.</param>
/// <param name="Columns">
/// The columns, or <c>null</c> when this view was not one of the ones asked about. Null means
/// "ask for them", not "there are none" - <paramref name="ColumnCount"/> says how many there are.
/// </param>
public sealed record SchemaClassification(
    string Name,
    string View,
    string Classification,
    string? Description,
    long Rows,
    int ColumnCount,
    IReadOnlyList<SchemaColumn>? Columns);

/// <summary>One column.</summary>
/// <param name="Column">What to type.</param>
/// <param name="Name">The human name.</param>
/// <param name="Type">The SQL type it is cast to.</param>
/// <param name="EnumValues">The permitted values, where the guideline constrains them.</param>
/// <param name="Description">What it means, from the guideline.</param>
public sealed record SchemaColumn(
    string Column,
    string? Name,
    string Type,
    IReadOnlyList<string>? EnumValues,
    string? Description);

/// <summary>One relation, in both the forms it can be used in.</summary>
/// <param name="View">The view to join in query_properties.</param>
/// <param name="EdgeType">The edge label to traverse in query_graph.</param>
/// <param name="SubjectColumn">The column naming the subject end.</param>
/// <param name="ObjectColumn">The column naming the object end.</param>
/// <param name="From">The classifications at the subject end.</param>
/// <param name="To">The classifications at the object end.</param>
/// <param name="Label">The label from the ontology.</param>
public sealed record SchemaRelation(
    string View,
    string EdgeType,
    string SubjectColumn,
    string ObjectColumn,
    IReadOnlyList<string> From,
    IReadOnlyList<string> To,
    string? Label);

/// <summary>What the two query tools answer.</summary>
/// <param name="Columns">The column names, in order.</param>
/// <param name="Rows">The rows, or a preview of them when the result went into a handle.</param>
/// <param name="RowCount">How many rows the query produced.</param>
/// <param name="Handle">The name the full result is kept under, when it was kept.</param>
/// <param name="Truncated">Whether the rows shown are fewer than the rows found.</param>
/// <param name="AsOf">How current the projection is.</param>
/// <param name="Withheld">
/// Values removed on the way out. Absent in normal operation; a number here means the layer
/// underneath let something through that it should not have.
/// </param>
public sealed record QueryToolResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    int RowCount,
    string? Handle,
    bool Truncated,
    string? AsOf,
    int? Withheld);
