// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Runtime.CompilerServices;
using System.Text.Json;

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection.Entities;

using Gaeco.Mcp.Domain.Models;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Domain.Schema;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

using Npgsql;

using NpgsqlTypes;

namespace Gaeco.Mcp.Infrastructure.Repositories;

/// <inheritdoc />
public class CatalogRepository(
    McpDbContext context,
    ILogger<CatalogRepository> logger) : ICatalogRepository
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ReplaceGuidelineClassificationAsync(
        GuidelineClassification classification,
        IReadOnlyList<GuidelineEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var guidelineId = classification.GuidelineId;
        var identifier = classification.ClassificationIdentifier;

        await using var transaction = await OwnTransactionAsync(cancellationToken);
        await LockCatalogAsync(cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO guideline_classification
               (guideline_id, classification_identifier, display_name, description)
             VALUES ({guidelineId}, {identifier}, {classification.DisplayName}, {classification.Description})
             ON CONFLICT (guideline_id, classification_identifier) DO UPDATE
                SET display_name = EXCLUDED.display_name,
                    description  = EXCLUDED.description
             """, cancellationToken);

        // Replaced, not merged: the event is the complete classification.
        await context.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM guideline_entry
              WHERE guideline_id = {guidelineId} AND classification_identifier = {identifier}
             """, cancellationToken);

        // The first of a repeated classification property id wins. IFC repeats some, and the key
        // has room for one of them.
        var unique = entries
            .DistinctBy(e => e.ClassificationPropertyId, StringComparer.Ordinal)
            .ToList();

        await InsertEntriesAsync(guidelineId, identifier, unique, cancellationToken);

        var renamed = await MergeClassificationAsync(identifier, cancellationToken);

        await CommitOwnAsync(transaction, cancellationToken);

        logger.LogDebug(
            "Guideline {GuidelineId}: classification {Classification} applied with {Entries} "
            + "classification properties; {Renamed} other views renamed.",
            guidelineId, identifier, unique.Count, renamed);

        return [identifier];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> DeleteGuidelineClassificationAsync(
        Guid guidelineId,
        string classificationIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await OwnTransactionAsync(cancellationToken);
        await LockCatalogAsync(cancellationToken);

        var removed = await context.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM guideline_classification
              WHERE guideline_id = {guidelineId} AND classification_identifier = {classificationIdentifier}
             """, cancellationToken);

        removed += await context.Database.ExecuteSqlAsync(
            $"""
             DELETE FROM guideline_entry
              WHERE guideline_id = {guidelineId} AND classification_identifier = {classificationIdentifier}
             """, cancellationToken);

        if (removed == 0)
        {
            // Delivered twice, or deleted before it ever arrived. Either way there is nothing here.
            await CommitOwnAsync(transaction, cancellationToken);
            return [];
        }

        await MergeClassificationAsync(classificationIdentifier, cancellationToken);

        await CommitOwnAsync(transaction, cancellationToken);

        logger.LogInformation(
            "Guideline {GuidelineId}: classification {Classification} removed.",
            guidelineId, classificationIdentifier);

        return [classificationIdentifier];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> DeleteGuidelineAsync(
        Guid guidelineId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await OwnTransactionAsync(cancellationToken);
        await LockCatalogAsync(cancellationToken);

        var defined = await context.GuidelineClassifications
            .AsNoTracking()
            .Where(g => g.GuidelineId == guidelineId)
            .Select(g => g.ClassificationIdentifier)
            .ToListAsync(cancellationToken);

        var withEntries = await context.GuidelineEntries
            .AsNoTracking()
            .Where(g => g.GuidelineId == guidelineId)
            .Select(g => g.ClassificationIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);

        var identifiers = defined
            .Union(withEntries, StringComparer.Ordinal)
            .OrderBy(i => i, StringComparer.Ordinal)
            .ToList();

        if (identifiers.Count == 0)
        {
            await CommitOwnAsync(transaction, cancellationToken);
            return [];
        }

        await context.Database.ExecuteSqlAsync(
            $"DELETE FROM guideline_classification WHERE guideline_id = {guidelineId}", cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"DELETE FROM guideline_entry WHERE guideline_id = {guidelineId}", cancellationToken);

        // Names minted once at the end rather than per classification. A guideline the size of IFC
        // takes over a thousand classifications with it, and each re-mint reads the whole
        // catalogue.
        var removedAny = false;

        foreach (var identifier in identifiers)
            removedAny |= await MergeClassificationAsync(identifier, cancellationToken, mintNames: false) < 0;

        if (removedAny)
            await MintViewNamesAsync(arriving: null, cancellationToken);

        await CommitOwnAsync(transaction, cancellationToken);

        logger.LogInformation(
            "Guideline {GuidelineId} removed with its {Count} classifications.",
            guidelineId, identifiers.Count);

        return identifiers;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetUseCasesNamingAsync(
        IReadOnlyCollection<string> classificationIdentifiers,
        CancellationToken cancellationToken = default)
    {
        if (classificationIdentifiers.Count == 0)
            return [];

        var identifiers = classificationIdentifiers.ToList();

        return await context.Set<ProjectedClassificationRights>()
            .AsNoTracking()
            .Where(r => identifiers.Contains(r.ClassificationIdentifier))
            .Select(r => r.UseCaseId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Serialises the writers of the classification catalogue, until the transaction ends.
    /// </summary>
    /// <remarks>
    /// The view names are minted over every classification at once, so two writers interleaving
    /// would each mint against a catalogue the other is changing, and meet on the unique index.
    /// </remarks>
    private Task LockCatalogAsync(CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext('classification'))", cancellationToken);

    /// <summary>Inserts the entries of one classification of one guideline.</summary>
    /// <remarks>
    /// One statement with the rows as a JSON parameter: IFC classifications have hundreds of
    /// properties, and a replay applies every classification of every guideline.
    /// </remarks>
    private async Task InsertEntriesAsync(
        Guid guidelineId,
        string classificationIdentifier,
        IReadOnlyList<GuidelineEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
            return;

        var rows = JsonSerializer.Serialize(entries.Select(e => new
        {
            classification_property_id = e.ClassificationPropertyId,
            property_identifier = e.PropertyIdentifier,
            ordinal = e.Ordinal,
            display_name = e.DisplayName,
            data_type = e.DataType,
            enum_values = e.EnumValues,
            description = e.Description
        }));

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO guideline_entry
               (guideline_id, classification_identifier, classification_property_id,
                property_identifier, ordinal, display_name, data_type, enum_values, description)
             SELECT {guidelineId}, {classificationIdentifier}, r.classification_property_id,
                    r.property_identifier, r.ordinal, r.display_name, r.data_type, r.enum_values,
                    r.description
               FROM jsonb_to_recordset({rows}::jsonb) AS r(
                      classification_property_id text, property_identifier text, ordinal integer,
                      display_name text, data_type text, enum_values text[], description text)
             """, cancellationToken);
    }

    /// <summary>
    /// Rebuilds the catalogue entry of one classification from the guidelines that define it.
    /// </summary>
    /// <remarks>
    /// Two guidelines may define the same classification, and the graph and the views know it by
    /// its identifier alone. Where they disagree, the guideline with the lowest id speaks: arbitrary,
    /// but the same on every replay, which matters for names a model may have learned. The columns
    /// are the union of the properties, minted in guideline order, first definition winning.
    /// </remarks>
    /// <returns>
    /// -1 when no guideline defines the classification and it was removed; otherwise how many other
    /// views were renamed to make room for it.
    /// </returns>
    private async Task<int> MergeClassificationAsync(
        string identifier, CancellationToken cancellationToken, bool mintNames = true)
    {
        var definition = await context.GuidelineClassifications
            .AsNoTracking()
            .Where(g => g.ClassificationIdentifier == identifier)
            .OrderBy(g => g.GuidelineId)
            .FirstOrDefaultAsync(cancellationToken);

        if (definition is null)
        {
            // The properties follow by the cascade on their foreign key.
            var deleted = await context.Database.ExecuteSqlAsync(
                $"DELETE FROM classification WHERE identifier = {identifier}", cancellationToken);

            // A freed name goes back to whoever the ordering gives it to, so the names stay a
            // function of the catalogue alone.
            if (deleted > 0 && mintNames)
                await MintViewNamesAsync(arriving: null, cancellationToken);

            return -1;
        }

        var viewName = await context.Classifications
            .AsNoTracking()
            .Where(c => c.Identifier == identifier)
            .Select(c => c.ViewName)
            .FirstOrDefaultAsync(cancellationToken);

        var renamed = 0;

        // A classification already in the catalogue keeps its name: the set of classifications,
        // and so the minting, is unchanged.
        if (viewName is null)
            (viewName, renamed) = await MintViewNamesAsync(identifier, cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO classification (identifier, display_name, description, view_name)
             VALUES ({identifier}, {definition.DisplayName}, {definition.Description}, {viewName})
             ON CONFLICT (identifier) DO UPDATE
                SET display_name = EXCLUDED.display_name,
                    description  = EXCLUDED.description,
                    view_name    = EXCLUDED.view_name
             """, cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"DELETE FROM classification_property WHERE classification_identifier = {identifier}",
            cancellationToken);

        // Only what the column names are minted from. The rest of each row (IFC descriptions run to
        // paragraphs) is copied inside the database below.
        var entries = await context.GuidelineEntries
            .AsNoTracking()
            .Where(g => g.ClassificationIdentifier == identifier)
            .OrderBy(g => g.GuidelineId)
            .ThenBy(g => g.Ordinal)
            .Select(g => new { g.PropertyIdentifier, g.DisplayName })
            .ToListAsync(cancellationToken);

        // Reserved per classification: every generated view carries these two itself.
        var columnNames = new UniqueNames();
        columnNames.Take("id");
        columnNames.Take("name");

        var columns = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            if (columns.ContainsKey(entry.PropertyIdentifier))
                continue;

            // A display name equal to the identifier is the fallback for a missing name; the column
            // is then minted from the identifier alone.
            var name = string.Equals(entry.DisplayName, entry.PropertyIdentifier, StringComparison.Ordinal)
                ? null
                : entry.DisplayName;

            columns[entry.PropertyIdentifier] = columnNames.Take(SqlNaming.Column(entry.PropertyIdentifier, name));
        }

        if (columns.Count == 0)
            return renamed;

        var minted = JsonSerializer.Serialize(
            columns.Select(c => new { property_identifier = c.Key, column_name = c.Value }));

        // DISTINCT ON in the order the names were minted in, so the definition a property is
        // described by is the one its column name came from: the first guideline's, first place.
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO classification_property
               (classification_identifier, property_identifier, display_name,
                column_name, data_type, enum_values, description)
             SELECT DISTINCT ON (g.property_identifier)
                    g.classification_identifier, g.property_identifier, g.display_name,
                    n.column_name, g.data_type, g.enum_values, g.description
               FROM guideline_entry g
               JOIN jsonb_to_recordset({minted}::jsonb) AS n(property_identifier text, column_name text)
                 ON n.property_identifier = g.property_identifier
              WHERE g.classification_identifier = {identifier}
              ORDER BY g.property_identifier, g.guideline_id, g.ordinal
             """, cancellationToken);

        return renamed;
    }

    /// <summary>
    /// Works out the view name of every classification the catalogue holds - plus
    /// <paramref name="arriving"/>, which is about to be written - and corrects the rows whose name
    /// has been displaced.
    /// </summary>
    /// <remarks>
    /// The same approach as the relation views: minted over the whole catalogue, ordered by
    /// identifier, so the names depend on which classifications exist and not on the order the
    /// events brought them in. A replay ends with the names the original run had. A name only moves
    /// when a classification arrives that sorts ahead of one that had claimed the plain form - or
    /// leaves, and hands it back.
    /// <para/>
    /// The two index views are reserved first, so a classification whose URI happens to end in
    /// Node or Property gets a suffix instead of silently replacing them.
    /// </remarks>
    /// <returns>The name of <paramref name="arriving"/>, and how many existing rows were renamed.</returns>
    private async Task<(string? ViewName, int Renamed)> MintViewNamesAsync(
        string? arriving, CancellationToken cancellationToken)
    {
        var existing = await context.Classifications
            .AsNoTracking()
            .Select(c => new { c.Identifier, c.ViewName })
            .ToListAsync(cancellationToken);

        var identifiers = existing.Select(e => e.Identifier);

        if (arriving is not null)
            identifiers = identifiers.Append(arriving);

        var names = new UniqueNames();
        names.Take(ViewGenerator.NodeIndexView);
        names.Take(ViewGenerator.PropertyIndexView);

        var minted = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var identifier in identifiers
                     .Distinct(StringComparer.Ordinal)
                     .OrderBy(i => i, StringComparer.Ordinal))
        {
            minted[identifier] = names.Take(SqlNaming.ClassificationView(identifier));
        }

        var renamed = existing
            .Where(e => !string.Equals(minted[e.Identifier], e.ViewName, StringComparison.Ordinal))
            .ToList();

        if (renamed.Count > 0)
        {
            // Two steps, because Postgres checks a unique index row by row: renaming v_x_2 to v_x
            // while another row still holds v_x fails, whichever order the rows are taken in. The
            // placeholder is unique because the identifier is, and no generated name starts with #.
            var renamedIdentifiers = renamed.Select(r => r.Identifier).ToArray();

            await context.Database.ExecuteSqlAsync(
                $"""
                 UPDATE classification
                    SET view_name = '#' || identifier
                  WHERE identifier = ANY({renamedIdentifiers})
                 """, cancellationToken);

            foreach (var row in renamed)
            {
                logger.LogInformation(
                    "Classification {Identifier} is renamed from {OldView} to {NewView}.",
                    row.Identifier, row.ViewName, minted[row.Identifier]);

                await context.Database.ExecuteSqlAsync(
                    $"""
                     UPDATE classification SET view_name = {minted[row.Identifier]}
                      WHERE identifier = {row.Identifier}
                     """, cancellationToken);
            }
        }

        return (arriving is null ? null : minted[arriving], renamed.Count);
    }

    /// <inheritdoc />
    public async Task<CatalogueSummary> ReplaceRelationsAsync(
        Guid ontologyId,
        IReadOnlyList<OntologyRelation> relations,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await OwnTransactionAsync(cancellationToken);

        var arriving = relations.Select(r => r.PropertyUri).Distinct(StringComparer.Ordinal).ToArray();

        var known = await context.OntologyRelations
            .AsNoTracking()
            .Where(r => arriving.Contains(r.PropertyUri))
            .Select(r => r.PropertyUri)
            .Distinct()
            .ToListAsync(cancellationToken);

        // This file's rows only. The other ontologies describe other parts of the world and have
        // not been re-read; deleting them here left whichever file arrived last as the whole
        // ontology, which on this platform meant one relation in place of two hundred thousand.
        await context.Database.ExecuteSqlAsync(
            $"DELETE FROM ontology_relation WHERE ontology_id = {ontologyId}", cancellationToken);

        // Named before anything is written, over what survived the delete plus what is about to
        // arrive. Both names have to be unique across every loaded ontology - the name is minted
        // from the local part of the property URI, and two ontologies are perfectly entitled to
        // define a hasPart each. They are two different relations and need two views, which is a
        // clash no single file can see.
        //
        // Ordered by URI, so the result does not depend on which file was read first: a model that
        // learned r_has_address in one conversation finds it in the next.
        var names = await MintRelationNamesAsync(relations, cancellationToken);

        foreach (var relation in relations)
        {
            var (viewName, edgeType) = names[relation.PropertyUri];
            relation.ViewName = viewName;
            relation.EdgeType = edgeType;
        }

        // Written with COPY rather than a statement per row. IFC declares its four object
        // properties over every pair of classes they can join, which is two hundred thousand rows
        // - and two hundred thousand round trips is not a slow import, it is an import that does
        // not finish. This ontology's rows were just deleted, so nothing can conflict.
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();

        await using (var writer = await connection.BeginBinaryImportAsync(
            """
            COPY ontology_relation
              (ontology_id, property_uri, domain_uri, range_uri, label,
               view_name, edge_type, subject_column, object_column)
            FROM STDIN (FORMAT BINARY)
            """, cancellationToken))
        {
            foreach (var relation in relations)
            {
                await writer.StartRowAsync(cancellationToken);
                await writer.WriteAsync(ontologyId, NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(relation.PropertyUri, NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(relation.DomainUri, NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(relation.RangeUri, NpgsqlDbType.Text, cancellationToken);

                if (relation.Label is null)
                    await writer.WriteNullAsync(cancellationToken);
                else
                    await writer.WriteAsync(relation.Label, NpgsqlDbType.Text, cancellationToken);

                await writer.WriteAsync(relation.ViewName, NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(relation.EdgeType, NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(relation.SubjectColumn, NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(relation.ObjectColumn, NpgsqlDbType.Text, cancellationToken);
            }

            await writer.CompleteAsync(cancellationToken);
        }

        var summary = await SummariseAsync(names, [.. arriving.Except(known, StringComparer.Ordinal)], cancellationToken);

        await CommitOwnAsync(transaction, cancellationToken);

        logger.LogInformation(
            "Ontology {Id}: {Count} relations written; catalogue now {Total} relations from "
            + "{Ontologies} ontologies over {Views} relation views.",
            ontologyId, relations.Count, summary.RelationCount, summary.OntologyCount,
            summary.EdgeTypes.Count);

        return summary;
    }

    /// <summary>
    /// Works out the view name and edge type of every object property the catalogue will hold, and
    /// corrects the rows already in it whose names the new file has displaced.
    /// </summary>
    /// <remarks>
    /// The work is per distinct property rather than per row - a few hundred either way, whatever
    /// the two hundred thousand rows behind them say - and the rows that keep their names are not
    /// rewritten at all, which is nearly all of them nearly always. A name only moves when a new
    /// ontology introduces a property that sorts ahead of one that had claimed the plain form.
    /// </remarks>
    private async Task<IReadOnlyDictionary<string, (string ViewName, string EdgeType)>>
        MintRelationNamesAsync(
            IReadOnlyList<OntologyRelation> arriving, CancellationToken cancellationToken)
    {
        var existing = await context.OntologyRelations
            .AsNoTracking()
            .Select(r => new { r.PropertyUri, r.ViewName, r.EdgeType })
            .Distinct()
            .ToListAsync(cancellationToken);

        var properties = existing.Select(e => e.PropertyUri)
            .Concat(arriving.Select(r => r.PropertyUri))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(uri => uri, StringComparer.Ordinal)
            .ToList();

        var viewNames = new UniqueNames();
        var edgeTypes = new UniqueNames();
        var minted = new Dictionary<string, (string ViewName, string EdgeType)>(StringComparer.Ordinal);

        foreach (var propertyUri in properties)
        {
            minted[propertyUri] = (
                viewNames.Take(SqlNaming.RelationView(propertyUri)),
                edgeTypes.Take(SqlNaming.EdgeType(propertyUri)));
        }

        foreach (var row in existing)
        {
            var (viewName, edgeType) = minted[row.PropertyUri];

            if (string.Equals(row.ViewName, viewName, StringComparison.Ordinal)
                && string.Equals(row.EdgeType, edgeType, StringComparison.Ordinal))
                continue;

            logger.LogInformation(
                "Relation {PropertyUri} is renamed from {OldView} to {NewView}.",
                row.PropertyUri, row.ViewName, viewName);

            await context.Database.ExecuteSqlAsync(
                $"""
                 UPDATE ontology_relation
                    SET view_name = {viewName}, edge_type = {edgeType}
                  WHERE property_uri = {row.PropertyUri}
                 """, cancellationToken);
        }

        return minted;
    }

    /// <summary>What the catalogue holds once a change to it has been written.</summary>
    private async Task<CatalogueSummary> SummariseAsync(
        IReadOnlyDictionary<string, (string ViewName, string EdgeType)> names,
        IReadOnlyList<string> addedProperties,
        CancellationToken cancellationToken)
    {
        var relationCount = await context.OntologyRelations
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var ontologyCount = await context.OntologyRelations
            .AsNoTracking()
            .Select(r => r.OntologyId)
            .Distinct()
            .CountAsync(cancellationToken);

        // From the names just minted rather than from a query. An ontology that has just been
        // removed leaves its edge types in the graph store, which is the harmless direction: an
        // edge type nothing writes to costs nothing, and dropping one would take the edges with it.
        return new CatalogueSummary(
            relationCount,
            ontologyCount,
            names.Values.Select(n => n.EdgeType).Distinct(StringComparer.Ordinal).ToList(),
            addedProperties);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<GraphEdge> TypedEdgesAsync(
        IReadOnlyCollection<string> propertyUris,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var properties = propertyUris.ToArray();

        // Edges the union draws while this transaction is open are typed without its changes, and
        // this query would miss them. The lock makes the union wait for the commit.
        await GraphUnion.LockAsync(context, cancellationToken);

        // The same choice of edge type as the graph projection makes: the smallest one the catalogue
        // holds for the property.
        var edges = context.Database
            .SqlQuery<TypedEdge>(
                $"""
                 SELECT e.subject_id AS "SubjectId", t.edge_type AS "EdgeType", e.object_id AS "ObjectId"
                   FROM edge e
                   JOIN (SELECT property_uri, MIN(edge_type COLLATE "C") AS edge_type
                           FROM ontology_relation
                          WHERE property_uri = ANY({properties})
                          GROUP BY property_uri) t
                     ON t.property_uri = e.property_uri
                 """)
            .AsAsyncEnumerable();

        await foreach (var edge in edges.WithCancellation(cancellationToken))
            yield return new GraphEdge(edge.SubjectId, edge.EdgeType, edge.ObjectId);
    }

    private sealed class TypedEdge
    {
        public Guid SubjectId { get; init; }
        public string EdgeType { get; init; } = string.Empty;
        public Guid ObjectId { get; init; }
    }

    /// <summary>
    /// A transaction of its own, or none when the caller has one: inside a projection's batch the
    /// catalogue commits with the batch and its read position.
    /// </summary>
    private async Task<IDbContextTransaction?> OwnTransactionAsync(CancellationToken cancellationToken) =>
        context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

    private static Task CommitOwnAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken) =>
        transaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;

    /// <summary>
    /// How many guideline entries one statement of a rebuild resolves at most. Each entry is a row
    /// per group with rights on it, and a whole IFC use case in one statement outlasts the command
    /// timeout on a loaded host.
    /// </summary>
    private const int RebuildEntriesPerStatement = 5_000;

    /// <summary>How long a rebuild waits for the other consumer's rebuild of the same use case.</summary>
    private static readonly TimeSpan LockWaitTimeout = TimeSpan.FromMinutes(15);

    /// <inheritdoc />
    public async Task<int> RebuildVisiblePropertiesAsync(
        Guid useCaseId,
        IReadOnlyCollection<string>? classificationIdentifiers = null,
        CancellationToken cancellationToken = default)
    {
        // An empty array is not "everything": a caller handing over no classifications rebuilds
        // nothing.
        if (classificationIdentifiers is { Count: 0 })
            return 0;

        await using var transaction = await OwnTransactionAsync(cancellationToken);

        // Taken before the first write, released by the commit. Two consumers rebuild this table:
        // the guideline one when a classification changes, the access projection on every right
        // that moves - and both for the same use case, at the same time, under read committed.
        // Without the lock both insert the same missing rows, which fails on the primary key and
        // takes the whole message down with it.
        //
        // The lock is on the use case rather than the table: two use cases rebuilding at once do
        // not touch the same rows, and making them wait for each other would serialise an ingest
        // that has no reason to be serial.
        //
        // The other consumer may hold the lock for a whole first load, which takes minutes. Waiting
        // for it is not work, so the wait gets its own timeout instead of the command timeout.
        var commandTimeout = context.Database.GetCommandTimeout();
        context.Database.SetCommandTimeout(LockWaitTimeout);

        try
        {
            await context.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext('visible_property'), hashtext({useCaseId}::text))",
                cancellationToken);
        }
        finally
        {
            context.Database.SetCommandTimeout(commandTimeout);
        }

        // Everything is every classification with rights in the use case, and every one that
        // still has resolved rows, so rights withdrawn since are deleted too.
        var classifications = classificationIdentifiers?.ToArray()
            ?? await context.Database
                .SqlQuery<string>(
                    $"""
                     SELECT classification_identifier COLLATE "default" AS "Value"
                       FROM gaeco_access_classification_rights
                      WHERE use_case_id = {useCaseId}
                     UNION
                     SELECT classification_identifier
                       FROM visible_classification
                      WHERE use_case_id = {useCaseId}
                     """)
                .ToArrayAsync(cancellationToken);

        var entries = await context.Database
            .SqlQuery<ClassificationEntries>(
                $"""
                 SELECT classification_identifier AS "Identifier", count(*)::int AS "Entries"
                   FROM guideline_entry
                  WHERE classification_identifier = ANY({classifications})
                  GROUP BY classification_identifier
                 """)
            .ToDictionaryAsync(e => e.Identifier, e => e.Entries, StringComparer.Ordinal, cancellationToken);

        var written = 0;

        foreach (var chunk in ChunkByEntries(classifications, entries))
            written += await RebuildVisiblePropertiesChunkAsync(useCaseId, chunk, cancellationToken);

        await CommitOwnAsync(transaction, cancellationToken);

        logger.LogInformation(
            "Use case {UseCaseId}: {Count} visible properties written across {Classes} classifications.",
            useCaseId, written, classifications.Length);

        return written;
    }

    /// <summary>
    /// Splits classifications into groups of at most <see cref="RebuildEntriesPerStatement"/>
    /// guideline entries. A classification larger than that is a group of its own.
    /// </summary>
    private static IEnumerable<string[]> ChunkByEntries(
        IEnumerable<string> classifications,
        IReadOnlyDictionary<string, int> entries)
    {
        var chunk = new List<string>();
        var size = 0;

        foreach (var classification in classifications)
        {
            // A classification without entries still counts: its stale rows are deleted.
            var count = Math.Max(1, entries.GetValueOrDefault(classification));

            if (chunk.Count > 0 && size + count > RebuildEntriesPerStatement)
            {
                yield return [.. chunk];
                chunk.Clear();
                size = 0;
            }

            chunk.Add(classification);
            size += count;
        }

        if (chunk.Count > 0)
            yield return [.. chunk];
    }

    /// <summary>
    /// Brings the resolved rights of some classifications of a use case up to date in one statement,
    /// writing only rows that change.
    /// </summary>
    private async Task<int> RebuildVisiblePropertiesChunkAsync(
        Guid useCaseId,
        string[] classifications,
        CancellationToken cancellationToken)
    {
        // The join resolves a right through every guideline that defines its classification, by
        // the property identifier - see GuidelineEntry. The projection keeps the rights of one use
        // case, group and classification as one jsonb object, property identifier to right.
        //
        // The join goes by classification and looks each entry's property up in that object.
        // Expanding the object instead lets the planner join by property alone, which with IFC
        // reads every classification that shares a property (100 s for one batch). The comparison
        // takes the collation of guideline_entry so its index applies; equality is the same.
        //
        // The rights arrive as Read and Write and are stored as PropertyRight. MIN on the number,
        // not MAX: Write=1, Read=2, so the smaller number is the stronger grant. Nothing here acts
        // on the distinction - this service never writes - but the projection should still say
        // what the AccessService said. The grouping also folds two guidelines defining the same
        // classification into one row. The projection keeps only known rights; the filter stays
        // so a right of a newer contract can never turn into a grant.
        //
        // Rows that stay as they are are neither deleted nor updated: a rebuild after a guideline
        // upload touches only what changed, and the table does not bloat.
        var (read, write) = (AccessRights.Read, AccessRights.Write);
        var (readValue, writeValue) = ((int)PropertyRight.Read, (int)PropertyRight.Write);

        return await context.Database.ExecuteSqlAsync(
            $"""
             WITH resolved AS (
                  SELECT cr.user_group_id,
                         cr.use_case_id,
                         g.classification_identifier,
                         g.property_identifier,
                         MIN(CASE cr.properties ->> g.property_identifier
                             WHEN {write} THEN {writeValue} ELSE {readValue} END) AS access_right
                    FROM gaeco_access_classification_rights cr
                    JOIN guideline_entry g
                      ON g.classification_identifier = cr.classification_identifier COLLATE "default"
                   WHERE cr.use_case_id = {useCaseId}
                     AND cr.classification_identifier = ANY({classifications})
                     AND cr.properties ->> g.property_identifier IN ({read}, {write})
                   GROUP BY cr.user_group_id, cr.use_case_id,
                            g.classification_identifier, g.property_identifier),
             withdrawn AS (
                  DELETE FROM visible_property v
                   WHERE v.use_case_id = {useCaseId}
                     AND v.classification_identifier = ANY({classifications})
                     AND NOT EXISTS (
                         SELECT 1 FROM resolved r
                          WHERE r.user_group_id = v.user_group_id
                            AND r.classification_identifier = v.classification_identifier
                            AND r.property_identifier = v.property_identifier))
             INSERT INTO visible_property
               (user_group_id, use_case_id, classification_identifier, property_identifier, access_right)
             SELECT user_group_id, use_case_id, classification_identifier, property_identifier, access_right
               FROM resolved
             ON CONFLICT (user_group_id, use_case_id, classification_identifier, property_identifier)
             DO UPDATE SET access_right = EXCLUDED.access_right
              WHERE visible_property.access_right <> EXCLUDED.access_right
             """, cancellationToken);
    }

    private sealed class ClassificationEntries
    {
        public string Identifier { get; init; } = string.Empty;
        public int Entries { get; init; }
    }
}
