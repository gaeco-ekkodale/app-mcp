// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Gaeco.Mcp.Domain.Models;

/// <summary>
/// A classification, as <c>describe_schema</c> presents it and as the view generator reads it.
/// </summary>
/// <remarks>
/// The contribution of this table is <see cref="ViewName"/>: the translation from a datacat URI
/// into something a model can type. It exists in neither the guideline nor the ontology, and is
/// minted here.
/// <para/>
/// No use case column. Classifications are platform-wide; which of them a use case speaks of
/// follows from its access rights, and <c>describe_schema</c> joins against those rather than a
/// second membership table that could disagree.
/// <para/>
/// No guideline column either: the row merges every <see cref="GuidelineClassification"/> with the
/// same identifier, because the graph and the views know a classification by its identifier alone.
/// It exists as long as one guideline defines it.
/// </remarks>
[Table("classification")]
public class Classification
{
    /// <summary>The classification identifier, for IBPDI data a datacat class URI.</summary>
    [Key]
    [Column("identifier")]
    public string Identifier { get; set; } = string.Empty;

    /// <summary>The name from the guideline.</summary>
    [Required]
    [Column("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The description from the guideline. Handed to the model as part of the schema.</summary>
    [Column("description")]
    public string? Description { get; set; }

    /// <summary>The generated wide view over this classification, for example <c>v_building</c>.</summary>
    [Required]
    [Column("view_name")]
    public string ViewName { get; set; } = string.Empty;

    /// <summary>The properties of this classification.</summary>
    public List<ClassificationProperty> Properties { get; set; } = [];
}

/// <summary>
/// One property of one classification, with the two things the guideline does not supply: the
/// column name it appears under in the generated view, and the SQL type its text value is cast to.
/// </summary>
/// <remarks>
/// The cast is what lets the model write <c>WHERE gross_floor_area &gt; 4000</c> and mean it,
/// rather than comparing numbers as text.
/// <para/>
/// Merged from the <see cref="GuidelineEntry"/> rows of every guideline that defines the
/// classification.
/// </remarks>
[Table("classification_property")]
public class ClassificationProperty
{
    /// <summary>The classification the property belongs to.</summary>
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The property identifier, the same value the state topics key values by.</summary>
    [Column("property_identifier")]
    public string PropertyIdentifier { get; set; } = string.Empty;

    /// <summary>The name from the guideline.</summary>
    [Required]
    [Column("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The column this property appears as in the generated view, for example <c>gross_floor_area</c>.</summary>
    [Required]
    [Column("column_name")]
    public string ColumnName { get; set; } = string.Empty;

    /// <summary>One of <c>text</c>, <c>numeric</c>, <c>integer</c>, <c>boolean</c>, <c>date</c>.</summary>
    [Required]
    [Column("data_type")]
    public string DataType { get; set; } = string.Empty;

    /// <summary>The permitted values, where the guideline constrains them. Null when it does not.</summary>
    [Column("enum_values")]
    public string[]? EnumValues { get; set; }

    /// <summary>The description from the guideline.</summary>
    [Column("description")]
    public string? Description { get; set; }

    /// <summary>The classification the property belongs to.</summary>
    [ForeignKey(nameof(ClassificationIdentifier))]
    public Classification Classification { get; set; } = null!;
}

/// <summary>
/// One relation the ontology permits: which object property may join which classification to which.
/// </summary>
/// <remarks>
/// <see cref="ViewName"/> names the generated relation view. It is what removes the two things a
/// model reliably gets wrong when traversing: the URI literal, and which end of the edge a node
/// hangs off. <c>JOIN r_has_address ha ON ha.address_id = a.id</c> reads correctly by itself.
/// </remarks>
[Table("ontology_relation")]
public class OntologyRelation
{
    /// <summary>
    /// The ontology file this came out of.
    /// </summary>
    /// <remarks>
    /// Part of the key, because the platform has more than one ontology and they stand beside each
    /// other rather than in front of each other: IBPDI names the relations between portfolios and
    /// buildings, the IFC file names the ones between IFC classes, and a third adds what gaeco
    /// itself defines. An upload replaces the rows of its own file and leaves the others alone.
    /// Replacing the whole table instead left whichever file arrived last as the entire ontology.
    /// </remarks>
    [Column("ontology_id")]
    public Guid OntologyId { get; set; }

    /// <summary>The object property, as its full URI.</summary>
    [Column("property_uri")]
    public string PropertyUri { get; set; } = string.Empty;

    /// <summary>The classification at the subject end.</summary>
    [Column("domain_uri")]
    public string DomainUri { get; set; } = string.Empty;

    /// <summary>The classification at the object end.</summary>
    [Column("range_uri")]
    public string RangeUri { get; set; } = string.Empty;

    /// <summary>The label from the ontology, where it has one.</summary>
    [Column("label")]
    public string? Label { get; set; }

    /// <summary>The generated view over this relation, for example <c>r_has_address</c>.</summary>
    [Required]
    [Column("view_name")]
    public string ViewName { get; set; } = string.Empty;

    /// <summary>
    /// The edge type this relation has in the graph store, for example <c>hasAddress</c>.
    /// </summary>
    /// <remarks>
    /// A URI is not a usable label in a graph query, so the local name of the property is minted
    /// as one and kept here rather than derived twice. It is what a caller writes between the
    /// square brackets of a traversal, and what the ingest creates the edge as - the two have to
    /// agree, and the way to make sure they do is to read the same column.
    /// </remarks>
    [Required]
    [Column("edge_type")]
    public string EdgeType { get; set; } = string.Empty;

    /// <summary>The column naming the subject end in the generated view, for example <c>building_id</c>.</summary>
    [Required]
    [Column("subject_column")]
    public string SubjectColumn { get; set; } = string.Empty;

    /// <summary>The column naming the object end in the generated view, for example <c>address_id</c>.</summary>
    [Required]
    [Column("object_column")]
    public string ObjectColumn { get; set; } = string.Empty;
}
