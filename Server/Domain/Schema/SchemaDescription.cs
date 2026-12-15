// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Domain.Schema;

/// <summary>
/// What a caller may ask about, in the words they have to type to ask it.
/// </summary>
/// <remarks>
/// Reduced to the rights of the caller before it is built, not after. A classification or property
/// the caller cannot read is described by nothing but its human name in <see cref="Withheld"/> -
/// its properties, view and identifier stay absent. That one name is a deliberate disclosure: it is
/// what lets "how warm are the server rooms?" be answered with "sensors exist, but your rights do
/// not cover them" instead of a false "there are no sensors", which reads as a statement about the
/// building rather than about the caller.
/// </remarks>
/// <param name="UseCaseId">The lens this description was built under.</param>
/// <param name="Classifications">The classifications, with their views and columns.</param>
/// <param name="Relations">The relations the ontology permits between them.</param>
/// <param name="Withheld">
/// The human names of the classifications this use case knows but the caller's rights do not
/// reach. Names only - there is nothing here to query.
/// </param>
/// <param name="Guidance">
/// The rule of thumb for choosing between the two query tools. It travels with the schema rather
/// than sitting in a tool description because it is about this data: which paths are fixed, which
/// are of unknown depth.
/// </param>
/// <param name="AsOf">How current the projection behind this schema is.</param>
public sealed record SchemaDescription(
    Guid UseCaseId,
    IReadOnlyList<ClassificationSchema> Classifications,
    IReadOnlyList<RelationSchema> Relations,
    IReadOnlyList<string> Withheld,
    string Guidance,
    DateTimeOffset? AsOf);

/// <summary>
/// The column names of one caller's vocabulary, which is all the result filter needs.
/// </summary>
/// <remarks>
/// Separate from <see cref="SchemaDescription"/> on purpose. The filter runs on every row of every
/// query and only ever asks two questions of a column name - is it one of ours, and may this
/// caller read it - while the description carries types, row counts, enum values and prose for a
/// model to read. Building the second to answer the first made the cost of describing the schema
/// the cost of every query.
/// </remarks>
/// <param name="Permitted">Columns this caller may read.</param>
/// <param name="Known">
/// Columns that belong to this schema at all. Today the two are the same set - a caller is
/// described exactly what they may read - which is why the filter never fires.
/// </param>
public sealed record ColumnVocabulary(
    IReadOnlySet<string> Permitted,
    IReadOnlySet<string> Known);

/// <summary>
/// One classification and the view that exposes it.
/// </summary>
/// <param name="Identifier">The datacat class URI. Needed for <c>query_graph</c>, which filters on it.</param>
/// <param name="Name">The human name, for the model to recognise what the caller is asking about.</param>
/// <param name="Description">The description from the guideline.</param>
/// <param name="ViewName">The view to select from, for example <c>v_building</c>.</param>
/// <param name="RowCount">
/// Roughly how many of these exist. An estimate, from the planner statistics rather than a count -
/// it is there so the model can tell a selective filter from one that will match everything.
/// </param>
/// <param name="ColumnCount">How many columns the caller may read, whether or not they are listed.</param>
/// <param name="Properties">
/// The columns, listed only for the views the caller asked about.
/// </param>
/// <remarks>
/// The columns are not always here, and that is the point. An IFC classification carries two
/// hundred and forty of them, and seven of those in one answer came to half a megabyte of text -
/// most of it property descriptions for columns the caller was never going to use. So the schema
/// answers with the index by default and the columns on request. <see cref="ColumnCount"/> is what
/// tells a model there is something to ask for.
/// </remarks>
public sealed record ClassificationSchema(
    string Identifier,
    string Name,
    string? Description,
    string ViewName,
    long RowCount,
    int ColumnCount,
    IReadOnlyList<PropertySchema> Properties);

/// <summary>
/// One column of a classification view.
/// </summary>
/// <param name="ColumnName">What to type in the query.</param>
/// <param name="Name">
/// The human name from the guideline, where it says more than the column name already does.
/// </param>
/// <param name="DataType">The SQL type the text value is cast to, which is what makes comparisons mean what they say.</param>
/// <param name="EnumValues">The permitted values, where the guideline constrains them.</param>
/// <param name="Description">The description from the guideline.</param>
public sealed record PropertySchema(
    string ColumnName,
    string? Name,
    string DataType,
    IReadOnlyList<string>? EnumValues,
    string? Description);

/// <summary>
/// One relation, in both forms the model might need it: as a view to join, and as an edge label to
/// traverse.
/// </summary>
/// <param name="ViewName">The relation view, for example <c>r_has_address</c>.</param>
/// <param name="EdgeType">The edge label to traverse in <c>query_graph</c>, for example <c>hasAddress</c>.</param>
/// <param name="PropertyUri">The ontology object property this relation is, as its full URI.</param>
/// <param name="SubjectColumn">The column naming the subject end, for example <c>building_id</c>.</param>
/// <param name="ObjectColumn">The column naming the object end, for example <c>address_id</c>.</param>
/// <param name="From">The classifications at the subject end that this caller can see.</param>
/// <param name="To">The classifications at the object end that this caller can see.</param>
/// <param name="Label">The label from the ontology, where it has one.</param>
/// <remarks>
/// One entry per view, and the ends are lists. An object property is free to be declared over
/// several classes at either end - IFC's are declared over hundreds - and the view is the same one
/// whichever pair a caller has in mind. Reporting it once per pair would repeat a single joinable
/// view until the description is longer than the data.
/// </remarks>
public sealed record RelationSchema(
    string ViewName,
    string EdgeType,
    string PropertyUri,
    string SubjectColumn,
    string ObjectColumn,
    IReadOnlyList<string> From,
    IReadOnlyList<string> To,
    string? Label);
