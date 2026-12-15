// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <summary>
/// Rebuilds the views the model writes its queries against.
/// </summary>
public interface IViewGenerator
{
    /// <summary>Drops and recreates every generated view from the current catalogue.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RegenerateAsync(CancellationToken cancellationToken = default);

    /// <summary>The DDL that would be applied, one command per view, without applying it. For tests.</summary>
    /// <param name="classifications">The classifications with their properties.</param>
    /// <param name="relations">The relations.</param>
    IEnumerable<string> BuildStatements(
        IReadOnlyList<Classification> classifications,
        IReadOnlyList<OntologyRelation> relations);
}

/// <inheritdoc />
public class ViewGenerator(
    McpDbContext context,
    ILogger<ViewGenerator> logger) : IViewGenerator
{
    /// <summary>
    /// How many classifications have their properties read at once. IFC declares up to 256
    /// properties per classification, so a block stays at a few megabytes.
    /// </summary>
    private const int ClassificationsPerRead = 100;

    /// <inheritdoc />
    /// <remarks>
    /// One command and transaction per view, so memory and locks stay bounded however large the
    /// catalogue is: IFC has three thousand classifications, and the whole set as one script takes
    /// hundreds of megabytes. A view is dropped and recreated atomically - a query on it waits
    /// the few milliseconds that takes and then reads the new definition, it never finds the
    /// view missing. Across views the set is mixed until the run ends: views not yet reached keep their
    /// old columns, new ones appear when their turn comes, and the views the catalogue no longer
    /// names are dropped last. A failing view stops the run and leaves the rest for the retry.
    /// </remarks>
    public async Task RegenerateAsync(CancellationToken cancellationToken = default)
    {
        // Names only; the properties are read a block at a time below.
        var classifications = await context.Classifications
            .AsNoTracking()
            .OrderBy(c => c.Identifier)
            .Select(c => new Classification { Identifier = c.Identifier, ViewName = c.ViewName })
            .ToListAsync(cancellationToken);

        // One row per view, taken in the database rather than by reading the catalogue in. The
        // rows behind a view differ only in which classifications they join, and there can be two
        // hundred thousand of them - none of which the DDL needs.
        var relations = await context.OntologyRelations
            .AsNoTracking()
            .Select(r => new OntologyRelation
            {
                ViewName = r.ViewName,
                PropertyUri = r.PropertyUri,
                SubjectColumn = r.SubjectColumn,
                ObjectColumn = r.ObjectColumn
            })
            .Distinct()
            .ToListAsync(cancellationToken);

        var current = classifications.Select(c => c.ViewName)
            .Concat(relations.Select(r => r.ViewName))
            .Append(NodeIndexView)
            .Append(PropertyIndexView)
            .ToHashSet(StringComparer.Ordinal);

        var relationViews = OnePerView(relations).ToList();
        int dropped;

        // One connection for the whole run rather than one from the pool per view.
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            if (classifications.Count > 0)
            {
                foreach (var statement in IndexViews())
                    await ExecuteAsync(statement, cancellationToken);
            }

            foreach (var block in classifications.Chunk(ClassificationsPerRead))
            {
                var properties = await ReadPropertiesAsync(block, cancellationToken);

                foreach (var classification in block)
                {
                    classification.Properties = [.. properties[classification.Identifier]];
                    await ExecuteAsync(ClassificationView(classification), cancellationToken);
                    classification.Properties = [];
                }
            }

            foreach (var relation in relationViews)
                await ExecuteAsync(RelationView(relation), cancellationToken);

            // Dropped even for an empty catalogue: after the last guideline is deleted, its views
            // would outlive it.
            dropped = await DropStaleViewsAsync(current, cancellationToken);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }

        logger.LogInformation(
            "Regenerated {Classes} classification views and {Relations} relation views; "
            + "{Dropped} views no longer in the catalogue were dropped.",
            classifications.Count, relationViews.Count, dropped);
    }

    /// <summary>
    /// The columns the DDL needs of the properties of these classifications, and nothing else:
    /// for IFC the descriptions alone are over a hundred megabytes.
    /// </summary>
    private async Task<ILookup<string, ClassificationProperty>> ReadPropertiesAsync(
        Classification[] block, CancellationToken cancellationToken)
    {
        var identifiers = block.Select(c => c.Identifier).ToList();

        var properties = await context.ClassificationProperties
            .AsNoTracking()
            .Where(p => identifiers.Contains(p.ClassificationIdentifier))
            .Select(p => new ClassificationProperty
            {
                ClassificationIdentifier = p.ClassificationIdentifier,
                PropertyIdentifier = p.PropertyIdentifier,
                ColumnName = p.ColumnName,
                DataType = p.DataType
            })
            .ToListAsync(cancellationToken);

        return properties.ToLookup(p => p.ClassificationIdentifier, StringComparer.Ordinal);
    }

    /// <summary>
    /// Runs the statements of one view as one command. Npgsql sends them in one round trip ending
    /// in a single Sync, so PostgreSQL runs them in one implicit transaction: all or none.
    /// </summary>
    private Task ExecuteAsync(string statements, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(statements, cancellationToken);

    /// <summary>
    /// Drops the generated views the catalogue no longer names.
    /// </summary>
    /// <remarks>
    /// Regenerating only ever dropped and recreated the views it was about to write, so a view
    /// whose classification or relation had gone stayed behind - still queryable, still answering,
    /// and no longer listed by <c>describe_schema</c>. A model does not write queries against a
    /// view it was never told about, but a person reading the schema finds hundreds of names that
    /// mean nothing, and the next thing to reuse one of those names inherits whatever it held.
    /// <para/>
    /// Only the two generated prefixes are considered, and only in this schema. Nothing else here
    /// creates a <c>v_</c> or an <c>r_</c>; the migrations create tables. Each view is dropped on
    /// its own, since nothing ties them together.
    /// </remarks>
    private async Task<int> DropStaleViewsAsync(
        IReadOnlySet<string> current, CancellationToken cancellationToken)
    {
        var generated = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT table_name AS "Value"
                  FROM information_schema.views
                 WHERE table_schema = 'public'
                   AND (table_name LIKE 'v\_%' OR table_name LIKE 'r\_%')
                """)
            .ToListAsync(cancellationToken);

        var stale = generated.Where(name => !current.Contains(name)).ToList();

        foreach (var name in stale)
        {
            // An identifier cannot be a parameter, so the name goes into the text. It came from
            // this schema's own catalogue and matched one of two prefixes, but it is still quoted
            // and doubled rather than trusted.
            var statement = "DROP VIEW IF EXISTS \""
                            + name.Replace("\"", "\"\"", StringComparison.Ordinal)
                            + "\" CASCADE";

            await context.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }

        return stale.Count;
    }

    /// <summary>
    /// The one view that spans every classification: id, name and where to look next.
    /// </summary>
    /// <remarks>
    /// It exists for the first step of almost every question. "Where is ekkodale?" is not a query
    /// against any one classification - it is a search for a name across all of them, and without
    /// this view the only way to write it is a UNION over every view the schema lists. The name is
    /// reserved in the ingest, so a classification that happens to be called Node cannot take it.
    /// </remarks>
    public const string NodeIndexView = "v_node";

    /// <summary>
    /// The one view that answers "tell me about this node" without the wide view.
    /// </summary>
    /// <remarks>
    /// A classification view carries every column the guideline declares - two hundred and more
    /// for IFC - and a single node fills a handful of them. Asking the wide view about one node
    /// returns a row that is mostly NULL and costs the model the whole column list to read. This
    /// view is the same data turned on its side: only the properties the node actually has, one
    /// per row, under the same column names the wide views use. The rights apply per row, because
    /// underneath it is <c>node_property</c> and its policy.
    /// </remarks>
    public const string PropertyIndexView = "v_property";

    /// <inheritdoc />
    public IEnumerable<string> BuildStatements(
        IReadOnlyList<Classification> classifications,
        IReadOnlyList<OntologyRelation> relations)
    {
        if (classifications.Count > 0)
        {
            foreach (var statement in IndexViews())
                yield return statement;
        }

        foreach (var classification in classifications)
            yield return ClassificationView(classification);

        foreach (var relation in OnePerView(relations))
            yield return RelationView(relation);
    }

    private static IEnumerable<string> IndexViews()
    {
        yield return NodeIndexViewDdl();
        yield return PropertyIndexViewDdl();
    }

    /// <summary>
    /// One statement per view, not per catalogue row. Every row sharing a view name describes the
    /// same set of edges - the filter is on the property URI and nothing else - so the rows beyond
    /// the first would each drop and recreate the view their predecessor just made.
    /// </summary>
    private static IEnumerable<OntologyRelation> OnePerView(IEnumerable<OntologyRelation> relations) =>
        relations.GroupBy(r => r.ViewName, StringComparer.Ordinal).Select(g => g.First());

    /// <summary>
    /// One wide view per classification: the union of its properties as typed columns.
    /// </summary>
    /// <remarks>
    /// One view per classification, not one per classification and use case. The view carries every
    /// property; which of them a caller actually sees is decided underneath it by the row level
    /// security. A property the caller may not read comes back NULL, so a WHERE on it matches
    /// nothing - the answer is empty rather than wrong.
    /// <para/>
    /// <c>security_invoker</c> is the load-bearing word in the statement. Without it the view runs
    /// with the privileges of its owner and the policies underneath do not apply at all.
    /// <para/>
    /// The properties of each node are folded into one <c>jsonb</c> object in a lateral subquery,
    /// so a node costs one index range scan, a filter on a column reads only the nodes of this
    /// classification, and a query that uses no property column skips the subquery entirely. With
    /// a <c>GROUP BY</c> over the join, such a filter would be a <c>HAVING</c> after
    /// aggregating every node, which the planner often answers with a scan of all properties.
    /// </remarks>
    private static string ClassificationView(Classification classification)
    {
        var sql = new StringBuilder();
        sql.Append("DROP VIEW IF EXISTS ").Append(classification.ViewName).AppendLine(" CASCADE;");
        sql.Append("CREATE VIEW ").Append(classification.ViewName)
           .AppendLine(" WITH (security_invoker = true) AS");
        sql.AppendLine("SELECT n.id,");
        sql.Append("       n.name");

        foreach (var property in classification.Properties.OrderBy(p => p.ColumnName, StringComparer.Ordinal))
        {
            var value = "p.v ->> " + Literal(property.PropertyIdentifier);

            sql.AppendLine(",");
            sql.Append("       ").Append(TryCast(value, property.DataType))
               .Append(" AS ").Append(property.ColumnName);
        }

        sql.AppendLine();
        sql.AppendLine("  FROM node n");
        sql.AppendLine("  LEFT JOIN LATERAL (SELECT jsonb_object_agg(np.property_identifier, np.value) AS v");
        sql.AppendLine("                       FROM node_property np");
        sql.AppendLine("                      WHERE np.node_id = n.id) p ON true");
        sql.Append(" WHERE n.classification_identifier = ")
           .Append(Literal(classification.Identifier)).AppendLine(";");
        AppendReaderGrant(sql, classification.ViewName);

        return sql.ToString();
    }

    /// <summary>
    /// The expression that turns a stored text value into the declared type - or into NULL.
    /// </summary>
    /// <remarks>
    /// Through the <c>mcp_try_*</c> functions the bootstrapper installs, never through a bare cast.
    /// The values were typed by people and imported from files, and a bare cast makes the whole
    /// view unusable the moment one of them does not conform: a single empty string in a boolean
    /// column took <c>SELECT * FROM v_building</c> down with it. A value that does not parse is a
    /// NULL in that row, and every other row keeps answering.
    /// <para/>
    /// Legacy declarations are folded into the four types the functions cover; anything unknown
    /// stays text, which is merely less useful rather than broken.
    /// </remarks>
    private static string TryCast(string value, string dataType) => dataType switch
    {
        "numeric" or "integer" or "bigint" => "mcp_try_numeric(" + value + ")",
        "boolean" => "mcp_try_boolean(" + value + ")",
        "timestamptz" => "mcp_try_timestamptz(" + value + ")",
        _ => value
    };

    /// <summary>
    /// The cross-classification index: every visible node, its name, and the view it lives in.
    /// </summary>
    /// <remarks>
    /// <c>security_invoker</c>, like every other generated view, so the node policy underneath
    /// decides what a caller finds here. The join to the catalogue only ever names the
    /// classification of a node the caller can already see.
    /// </remarks>
    private static string NodeIndexViewDdl()
    {
        var sql = new StringBuilder();
        sql.Append("DROP VIEW IF EXISTS ").Append(NodeIndexView).AppendLine(" CASCADE;");
        sql.Append("CREATE VIEW ").Append(NodeIndexView)
           .AppendLine(" WITH (security_invoker = true) AS");
        sql.AppendLine("SELECT n.id,");
        sql.AppendLine("       n.name,");
        sql.AppendLine("       n.classification_identifier AS classification,");
        sql.AppendLine("       c.view_name");
        sql.AppendLine("  FROM node n");
        sql.AppendLine("  LEFT JOIN classification c ON c.identifier = n.classification_identifier;");
        AppendReaderGrant(sql, NodeIndexView);

        return sql.ToString();
    }

    /// <summary>
    /// The property index: every filled, visible property of every node, one per row.
    /// </summary>
    /// <remarks>
    /// The column names come from the catalogue, so what this view calls a property is exactly
    /// what the wide view calls the same column - a model can read one and filter the other. The
    /// value stays text here; the typed form lives in the wide views, and a caller comparing
    /// numbers belongs there.
    /// <para/>
    /// No join to <c>node</c>: the property policy already requires a right on the classification,
    /// which makes the node visible, and the classification on the row is the node's by foreign key.
    /// </remarks>
    private static string PropertyIndexViewDdl()
    {
        var sql = new StringBuilder();
        sql.Append("DROP VIEW IF EXISTS ").Append(PropertyIndexView).AppendLine(" CASCADE;");
        sql.Append("CREATE VIEW ").Append(PropertyIndexView)
           .AppendLine(" WITH (security_invoker = true) AS");
        sql.AppendLine("SELECT p.node_id,");
        sql.AppendLine("       cp.column_name,");
        sql.AppendLine("       cp.display_name AS name,");
        sql.AppendLine("       p.value");
        sql.AppendLine("  FROM node_property p");
        sql.AppendLine("  JOIN classification_property cp");
        sql.AppendLine("    ON cp.classification_identifier = p.classification_identifier");
        sql.AppendLine("   AND cp.property_identifier = p.property_identifier;");
        AppendReaderGrant(sql, PropertyIndexView);

        return sql.ToString();
    }

    /// <summary>
    /// One view per relation, with the two ends named after the classifications they hold.
    /// </summary>
    /// <remarks>
    /// This is what removes the two things a model reliably gets wrong when traversing: the URI
    /// literal, and which end of the edge a node hangs off. <c>JOIN r_has_address ha ON
    /// ha.address_id = a.id</c> reads correctly by itself, even though the relation is modelled
    /// from the building towards the address.
    /// </remarks>
    private static string RelationView(OntologyRelation relation)
    {
        var sql = new StringBuilder();
        sql.Append("DROP VIEW IF EXISTS ").Append(relation.ViewName).AppendLine(" CASCADE;");
        sql.Append("CREATE VIEW ").Append(relation.ViewName)
           .AppendLine(" WITH (security_invoker = true) AS");
        sql.Append("SELECT subject_id AS ").Append(relation.SubjectColumn).AppendLine(",");
        sql.Append("       object_id  AS ").Append(relation.ObjectColumn).AppendLine();
        sql.AppendLine("  FROM edge");
        sql.Append(" WHERE property_uri = ").Append(Literal(relation.PropertyUri)).AppendLine(";");
        AppendReaderGrant(sql, relation.ViewName);

        return sql.ToString();
    }

    /// <summary>
    /// SELECT on a generated view for the reader. The views are the only objects the reader gets
    /// without a grant in a migration; it has no default privileges, so a new table stays closed.
    /// </summary>
    private static void AppendReaderGrant(StringBuilder sql, string viewName)
    {
        sql.Append("GRANT SELECT ON ").Append(viewName).Append(" TO ").Append(PostgresOptions.ReaderRole).AppendLine(";");
    }

    /// <summary>
    /// A SQL string literal.
    /// </summary>
    /// <remarks>
    /// These values are URIs out of the guideline and the ontology, not anything a caller typed -
    /// but they are still doubled up rather than trusted. A URI containing an apostrophe would
    /// otherwise turn a view definition into whatever it liked.
    /// </remarks>
    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
