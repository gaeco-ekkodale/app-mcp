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
/// A classification of which this user group, under this use case, may see at least one property:
/// <see cref="VisibleProperty"/> reduced to its classifications.
/// </summary>
/// <remarks>
/// Written only by a trigger on <c>visible_property</c>, so the two cannot disagree. The node and
/// edge policies read it instead of <c>visible_property</c>: it has one row where that table has
/// one per property.
/// </remarks>
[Table("visible_classification")]
public class VisibleClassification
{
    /// <summary>The Keycloak group GUID.</summary>
    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    /// <summary>The use case the grant applies under.</summary>
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }

    /// <summary>The classification.</summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;
}
