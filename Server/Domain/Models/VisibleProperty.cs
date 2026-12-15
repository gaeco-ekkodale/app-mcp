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
/// One grant: this user group, under this use case, may see this property of this classification.
/// </summary>
/// <remarks>
/// The whole rights model of this service is this one table. It is what every row level security
/// policy resolves against, and what <c>describe_schema</c> reduces the vocabulary by, so the two
/// can never drift apart - a property a caller cannot read is also a property no tool description
/// ever mentions to the model.
/// <para/>
/// A row exists only where access was granted. <see cref="PropertyRight.None"/> is the absence of
/// a row, never a row saying so.
/// </remarks>
[Table("visible_property")]
public class VisibleProperty
{
    /// <summary>The Keycloak group GUID.</summary>
    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    /// <summary>The use case the grant applies under.</summary>
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }

    /// <summary>The classification the property belongs to.</summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The property identifier.</summary>
    [Required]
    [Column("property_identifier")]
    public string PropertyIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// Read or write, the strongest of the group's rights on the property. This service only ever
    /// reads, so the distinction is carried rather than acted on - it is there so the projection
    /// stays a faithful copy of the AccessService.
    /// </summary>
    [Column("access_right")]
    public PropertyRight AccessRight { get; set; }
}
