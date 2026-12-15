// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection.Entities;
using Gaeco.UseCase.Projection.Entities;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Query;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Domain.Schema;

using Microsoft.EntityFrameworkCore;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <inheritdoc />
public class SchemaQueries(McpDbContext context) : ISchemaQueries
{
    /// <summary>
    /// What the model is told about choosing between the two query tools.
    /// </summary>
    /// <remarks>
    /// It travels with the schema rather than sitting in a tool description, because it is advice
    /// about this data rather than about the tools: which paths are fixed and which are of unknown
    /// depth is a property of the ontology in front of the caller.
    /// </remarks>
    private const string ToolGuidance =
        "Paths of known length whose ends are selective belong in query_properties: the planner may " +
        "start at whichever end is smaller and meet in the middle, which a traversal written in one " +
        "direction cannot. Traversals of unknown depth, or where the intermediate classifications " +
        "are not known in advance, belong in query_graph. " +
        "Pass intermediate results on as handles instead of listing identifiers: both query tools " +
        "accept a $handle wherever a set of ids is meant. " +
        "When you do not know which view holds a thing, start at v_node(id, name, classification, " +
        "view_name): it spans every node you may see, name is indexed for ILIKE, and view_name says " +
        "where to look next. " +
        "Three more shortcuts for query_properties: v_property(node_id, column_name, name, value) " +
        "lists the filled properties of a node without the wide view - the answer to 'tell me " +
        "about X'. mcp_ancestors(id) returns everything above a node - room, storey, building, " +
        "address - as (id, name, classification, depth), which locates a thing in one call. " +
        "mcp_distance_km(lat1, lon1, lat2, lon2) measures kilometres between coordinates for " +
        "'within N km of' questions.";

    /// <inheritdoc />
    public async Task<IReadOnlyList<UseCaseSummary>> GetUseCasesAsync(
        IReadOnlyList<Guid> userGroupIds, CancellationToken cancellationToken = default)
    {
        if (userGroupIds.Count == 0)
            return [];

        var rows = await context.VisibleProperties
            .AsNoTracking()
            .Where(v => userGroupIds.Contains(v.UserGroupId))
            .GroupBy(v => v.UseCaseId)
            .Select(g => new
            {
                UseCaseId = g.Key,
                Classifications = g.Select(v => v.ClassificationIdentifier).Distinct().Count(),
                Properties = g.Select(v => v.PropertyIdentifier).Distinct().Count()
            })
            .ToListAsync(cancellationToken);

        // Left join in effect: a use case is listed on the strength of its rights, and the name is
        // whatever the use case projection holds so far. A right that arrives before the name
        // would otherwise hide a use case the caller is entitled to.
        var useCaseIds = rows.Select(r => r.UseCaseId).ToList();
        var names = await context.Set<ProjectedUseCase>()
            .AsNoTracking()
            .Where(u => useCaseIds.Contains(u.UseCaseId))
            .ToDictionaryAsync(u => u.UseCaseId, u => u.Name, cancellationToken);

        return rows
            .Select(r => new UseCaseSummary(
                r.UseCaseId,
                names.GetValueOrDefault(r.UseCaseId),
                r.Classifications,
                r.Properties))
            .OrderBy(u => u.Id)
            .ToList();
    }

    /// <summary>How much of a property description is worth the room it takes.</summary>
    /// <remarks>
    /// The descriptions of the IFC properties are standards prose, several sentences of it, and
    /// they were two thirds of everything this tool returned. The first line or so carries what
    /// tells one column from another; the rest is provenance.
    /// </remarks>
    private const int DescriptionLimit = 160;

    /// <summary>
    /// How many columns may be listed in one answer before the descriptions are dropped from it.
    /// </summary>
    /// <remarks>
    /// Set so that the largest single classification still comes back fully described - that is
    /// the call worth paying for - and asking for several of them at once gets the names and types
    /// without the prose instead of a quarter of a megabyte.
    /// </remarks>
    private const int DescribedColumnBudget = 260;

    /// <summary>
    /// One column, without the parts of it that repeat something already there.
    /// </summary>
    /// <remarks>
    /// The display name is dropped when the column name was minted from it, which is the usual
    /// case - <c>Overall Width</c> and <c>overall_width</c> in the same object is a line of text
    /// that tells the model nothing it cannot see.
    /// </remarks>
    private static PropertySchema ToPropertySchema(ClassificationProperty property, bool withDescription)
    {
        var name = string.Equals(
            SqlNaming.Column(property.PropertyIdentifier, property.DisplayName),
            property.ColumnName,
            StringComparison.Ordinal)
            ? null
            : property.DisplayName;

        return new PropertySchema(
            property.ColumnName,
            name,
            property.DataType,
            property.EnumValues,
            withDescription ? Shorten(property.Description) : null);
    }

    /// <summary>Cuts a description at a word boundary, marking that it was cut.</summary>
    private static string? Shorten(string? description)
    {
        if (string.IsNullOrWhiteSpace(description) || description.Length <= DescriptionLimit)
            return description;

        var cut = description.LastIndexOf(' ', DescriptionLimit);

        return string.Concat(description.AsSpan(0, cut > 40 ? cut : DescriptionLimit), "…");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetVisibleClassificationsAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken = default)
    {
        if (userGroupIds.Count == 0)
            return [];

        return await context.VisibleClassifications
            .AsNoTracking()
            .Where(v => v.UseCaseId == useCaseId && userGroupIds.Contains(v.UserGroupId))
            .Select(v => v.ClassificationIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ColumnVocabulary> GetReadableColumnsAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        CancellationToken cancellationToken = default)
    {
        if (userGroupIds.Count == 0)
            return new ColumnVocabulary(EmptyNames, EmptyNames);

        // One join, in the database, returning column names and nothing else.
        var columns = await (
            from visible in context.VisibleProperties
            where visible.UseCaseId == useCaseId && userGroupIds.Contains(visible.UserGroupId)
            join property in context.ClassificationProperties
                on new { visible.ClassificationIdentifier, visible.PropertyIdentifier }
                equals new { property.ClassificationIdentifier, property.PropertyIdentifier }
            select property.ColumnName)
            .Distinct()
            .ToListAsync(cancellationToken);

        var classIdentifiers = await context.VisibleProperties
            .AsNoTracking()
            .Where(v => v.UseCaseId == useCaseId && userGroupIds.Contains(v.UserGroupId))
            .Select(v => v.ClassificationIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);

        var endpoints = await context.OntologyRelations
            .AsNoTracking()
            .Where(r => classIdentifiers.Contains(r.DomainUri) && classIdentifiers.Contains(r.RangeUri))
            .Select(r => new { r.SubjectColumn, r.ObjectColumn })
            .Distinct()
            .ToListAsync(cancellationToken);

        var known = columns
            .Concat(endpoints.SelectMany(e => new[] { e.SubjectColumn, e.ObjectColumn }))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The identity columns every generated view carries, and the names an aggregate lands
        // under when the model does not alias it.
        var permitted = known
            .Concat(["id", "name", "count", "anzahl"])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new ColumnVocabulary(permitted, known);
    }

    private static readonly IReadOnlySet<string> EmptyNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<SchemaDescription> DescribeAsync(
        Guid useCaseId,
        IReadOnlyList<Guid> userGroupIds,
        IReadOnlyList<string> views,
        CancellationToken cancellationToken = default)
    {
        var asOf = await GetAsOfAsync(cancellationToken);

        // Everything this use case talks about, visible to the caller or not. What the caller's
        // rights do not cover is named - by its human name and nothing else - so a question about
        // it can be answered with "you have no right to that" instead of "no such thing".
        //
        // The access rights are the only link between a use case and a classification. Every right
        // counts, whichever group holds it.
        var inUseCase = await (
            from right in context.Set<ProjectedClassificationRights>()
            where right.UseCaseId == useCaseId
            join classification in context.Classifications
                on right.ClassificationIdentifier equals classification.Identifier
            select new { classification.Identifier, classification.DisplayName })
            .Distinct()
            .ToListAsync(cancellationToken);

        if (userGroupIds.Count == 0)
        {
            return new SchemaDescription(
                useCaseId, [], [],
                WithheldOf(inUseCase.Select(c => c.DisplayName)),
                ToolGuidance, asOf);
        }

        var wanted = views.Count == 0
            ? null
            : views.Select(v => v.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // What this caller may read, under this lens. Everything below is reduced by it.
        var visible = await context.VisibleProperties
            .AsNoTracking()
            .Where(v => v.UseCaseId == useCaseId && userGroupIds.Contains(v.UserGroupId))
            .Select(v => new { v.ClassificationIdentifier, v.PropertyIdentifier })
            .Distinct()
            .ToListAsync(cancellationToken);

        if (visible.Count == 0)
        {
            return new SchemaDescription(
                useCaseId, [], [],
                WithheldOf(inUseCase.Select(c => c.DisplayName)),
                ToolGuidance, asOf);
        }

        var visibleByClass = visible
            .GroupBy(v => v.ClassificationIdentifier, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(v => v.PropertyIdentifier).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);

        var classIdentifiers = visibleByClass.Keys.ToList();

        var classifications = await context.Classifications
            .AsNoTracking()
            .Include(c => c.Properties)
            .Where(c => classIdentifiers.Contains(c.Identifier))
            .ToListAsync(cancellationToken);

        // A classification nobody has instances of is dropped. The model has enough to hold without
        // a vocabulary for data that is not there.
        var populated = await context.Nodes
            .AsNoTracking()
            .Where(n => classIdentifiers.Contains(n.ClassificationIdentifier))
            .GroupBy(n => n.ClassificationIdentifier)
            .Select(g => new { Identifier = g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(x => x.Identifier, x => x.Count, StringComparer.Ordinal, cancellationToken);

        var shown = classifications
            .Where(c => populated.ContainsKey(c.Identifier))
            .Select(c => new
            {
                Classification = c,
                Columns = c.Properties
                    .Where(p => visibleByClass[c.Identifier].Contains(p.PropertyIdentifier))
                    .OrderBy(p => p.ColumnName, StringComparer.Ordinal)
                    .ToList(),

                // Listed when this view was asked for, counted otherwise.
                Listed = wanted is not null && wanted.Contains(c.ViewName)
            })
            .Where(c => c.Columns.Count > 0)
            .ToList();

        // A budget for the whole answer rather than a limit per view. One IFC classification with
        // its descriptions is forty thousand characters and worth it; four of them is not, and the
        // part that grows fastest is the part that helps least once there is that much of it.
        var listedColumns = shown.Where(c => c.Listed).Sum(c => c.Columns.Count);
        var withDescriptions = listedColumns <= DescribedColumnBudget;

        var described = shown
            .Select(c => new ClassificationSchema(
                c.Classification.Identifier,
                c.Classification.DisplayName,
                c.Classification.Description,
                c.Classification.ViewName,
                populated[c.Classification.Identifier],
                c.Columns.Count,
                c.Listed
                    ? c.Columns.Select(p => ToPropertySchema(p, withDescriptions)).ToList()
                    : []))
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .ToList();

        var describedIdentifiers = described.Select(c => c.Identifier).ToHashSet(StringComparer.Ordinal);

        // Only relations between two classifications the caller can actually see. A relation into
        // the dark is not a path, it is an invitation to write a query that returns nothing.
        //
        // Filtered in the database. Reading the table in and filtering here meant loading every
        // row of it on every call to describe_schema, and IFC alone contributes two hundred
        // thousand - to arrive at the handful that join two visible classes.
        var visibleClasses = describedIdentifiers.ToList();

        var relations = await context.OntologyRelations
            .AsNoTracking()
            .Where(r => visibleClasses.Contains(r.DomainUri) && visibleClasses.Contains(r.RangeUri))
            .ToListAsync(cancellationToken);

        // Grouped by the view, because that is the thing the caller joins. The ends are gathered
        // from the rows behind it and reported as the sets they are.
        var describedRelations = relations
            .GroupBy(r => r.ViewName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new RelationSchema(
                g.Key,
                g.First().EdgeType,
                g.First().PropertyUri,
                g.First().SubjectColumn,
                g.First().ObjectColumn,
                g.Select(r => r.DomainUri).Distinct(StringComparer.Ordinal)
                    .OrderBy(u => u, StringComparer.Ordinal).ToList(),
                g.Select(r => r.RangeUri).Distinct(StringComparer.Ordinal)
                    .OrderBy(u => u, StringComparer.Ordinal).ToList(),
                g.First().Label))
            .ToList();

        var withheld = WithheldOf(inUseCase
            .Where(c => !visibleByClass.ContainsKey(c.Identifier))
            .Select(c => c.DisplayName));

        return new SchemaDescription(
            useCaseId, described, describedRelations, withheld,
            Guidance(described, withDescriptions), asOf);
    }

    /// <summary>The names of the classifications the caller's rights do not reach, sorted.</summary>
    private static IReadOnlyList<string> WithheldOf(IEnumerable<string> names) =>
        names.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The standing advice, plus whatever this particular answer left out.
    /// </summary>
    /// <remarks>
    /// A model handed a classification with <c>columnCount: 245</c> and no columns has to be told
    /// that this is an invitation rather than an empty schema, or it will write a query against
    /// column names it guessed.
    /// </remarks>
    private static string Guidance(IReadOnlyList<ClassificationSchema> described, bool withDescriptions)
    {
        var unlisted = described.Where(c => c.Properties.Count == 0).ToList();

        if (unlisted.Count == 0)
        {
            return withDescriptions
                ? ToolGuidance
                : ToolGuidance + " " + DescriptionsOmitted;
        }

        var note =
            $"The columns of {(unlisted.Count == described.Count ? "these views" : "the other views")} "
            + "are counted but not listed. Call describe_schema again with the views your query "
            + "needs - for example describe_schema(views: [\""
            + unlisted[0].ViewName
            + "\"]) - and do not write a query against a column you have not been shown.";

        return withDescriptions
            ? ToolGuidance + " " + note
            : ToolGuidance + " " + note + " " + DescriptionsOmitted;
    }

    private const string DescriptionsOmitted =
        "Descriptions were left out of this answer because too many columns were asked for at "
        + "once; ask for one view on its own to get them.";

    /// <inheritdoc />
    public async Task<DateTimeOffset?> GetAsOfAsync(CancellationToken cancellationToken = default)
    {
        return await context.Database
            .SqlQuery<DateTimeOffset?>($"SELECT max(updated_at) AS \"Value\" FROM graph_checkpoint")
            .SingleAsync(cancellationToken);
    }
}
