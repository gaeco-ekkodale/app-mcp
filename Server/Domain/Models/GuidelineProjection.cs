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
/// One classification as one guideline defines it.
/// </summary>
/// <remarks>
/// Two guidelines may define the same classification, so each definition is kept per guideline and
/// <see cref="Classification"/> is the merge over all of them. A classification without properties
/// still has a row, and still a view.
/// </remarks>
[Table("guideline_classification")]
public class GuidelineClassification
{
    /// <summary>The GuidelineService id of the guideline.</summary>
    [Column("guideline_id")]
    public Guid GuidelineId { get; set; }

    /// <summary>The classification, as both the guideline and the graph name it.</summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The name in this guideline, falling back to the identifier.</summary>
    [Required]
    [Column("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The description in this guideline.</summary>
    [Column("description")]
    public string? Description { get; set; }
}

/// <summary>
/// One classification property of one classification in one guideline, and the property it points
/// at.
/// </summary>
/// <remarks>
/// This is what an access right (<c>gaeco_access_classification_rights</c>) is resolved through, by
/// classification identifier and <see cref="PropertyIdentifier"/>. The classification identifier is
/// the datacat URI the graph is keyed by.
/// <para/>
/// The property definition is kept per guideline because <see cref="ClassificationProperty"/> is
/// merged from every guideline defining the classification, and rebuilt from the others when one
/// withdraws it.
/// </remarks>
[Table("guideline_entry")]
public class GuidelineEntry
{
    /// <summary>The GuidelineService id of the guideline.</summary>
    [Column("guideline_id")]
    public Guid GuidelineId { get; set; }

    /// <summary>The classification, as both the guideline and the graph name it.</summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The identifier of the classification property within the classification.</summary>
    [Required]
    [Column("classification_property_id")]
    public string ClassificationPropertyId { get; set; } = string.Empty;

    /// <summary>The property as the state topics name it.</summary>
    [Required]
    [Column("property_identifier")]
    public string PropertyIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// Where the classification property stands in the guideline. Column names are minted in this
    /// order, so it decides which of two clashing properties keeps the plain name.
    /// </summary>
    [Column("ordinal")]
    public int Ordinal { get; set; }

    /// <summary>The name of the property in this guideline, falling back to the identifier.</summary>
    [Required]
    [Column("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The SQL type the storage type of the property maps to.</summary>
    [Required]
    [Column("data_type")]
    public string DataType { get; set; } = string.Empty;

    /// <summary>The permitted values of an enumerated property. Null when it is not one.</summary>
    [Column("enum_values")]
    public string[]? EnumValues { get; set; }

    /// <summary>The description of the property in this guideline.</summary>
    [Column("description")]
    public string? Description { get; set; }
}
