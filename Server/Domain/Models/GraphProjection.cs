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
/// One thing in the graph, as the state topics describe it.
/// </summary>
/// <remarks>
/// There is deliberately no use case column. A use case is a lens on the data, not a partition of
/// it: the same building is the same building through whichever one you look at it. The lens is a
/// property of the session and is written per request into <c>reader_lens</c>, which is what the
/// row level security policies read.
/// </remarks>
[Table("node")]
public class Node
{
    /// <summary>The platform-wide node GUID, assigned by whichever producer first named this thing.</summary>
    [Key]
    [Column("id")]
    public Guid Id { get; set; }

    /// <summary>
    /// The guideline classification the node is an instance of, as its identifier - for IBPDI data
    /// a datacat class URI.
    /// </summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// A human-readable label, lifted out of the properties so that a text search has one column
    /// to run against rather than a join.
    /// </summary>
    [Column("name")]
    public string? Name { get; set; }

    /// <summary>When the projection last applied an event about this node.</summary>
    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One value on one node.
/// </summary>
/// <remarks>
/// Row-wise rather than a wide table, because an access right is granted per property. Row-wise
/// storage turns that into a single row level security policy; wide columns would need one policy
/// per column, or none at all.
/// </remarks>
[Table("node_property")]
public class NodeProperty
{
    /// <summary>The node the value belongs to.</summary>
    [Column("node_id")]
    public Guid NodeId { get; set; }

    /// <summary>
    /// The classification of the node, repeated here so the row level security can decide on the
    /// row alone. A foreign key on (<c>node_id</c>, <c>classification_identifier</c>) keeps it equal
    /// to the node's.
    /// </summary>
    [Required]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The guideline property identifier.</summary>
    [Required]
    [Column("property_identifier")]
    public string PropertyIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// The value, as text. The typed form is produced by the generated classification views, whose
    /// casts come from <see cref="ClassificationProperty.DataType"/>.
    /// </summary>
    [Column("value")]
    public string? Value { get; set; }
}

/// <summary>
/// One edge: subject, ontology object property, object.
/// </summary>
/// <remarks>
/// Kept in Postgres as well as ArcadeDB, and not out of indecision. Postgres holds it so that a
/// path of known length with selective ends can be joined in one statement, where the planner is
/// free to start at whichever end is smaller. ArcadeDB holds it so that a traversal of unknown
/// depth follows adjacency instead of re-entering an index at every level.
/// </remarks>
[Table("edge")]
public class Edge
{
    /// <summary>The node the relation starts at.</summary>
    [Column("subject_id")]
    public Guid SubjectId { get; set; }

    /// <summary>The ontology object property, as its full URI.</summary>
    [Required]
    [Column("property_uri")]
    public string PropertyUri { get; set; } = string.Empty;

    /// <summary>The node the relation points at.</summary>
    [Column("object_id")]
    public Guid ObjectId { get; set; }

    /// <summary>
    /// The classification of the subject, repeated here like on <see cref="NodeProperty"/>; a
    /// foreign key keeps it equal to the node's.
    /// </summary>
    [Required]
    [Column("subject_classification")]
    public string SubjectClassification { get; set; } = string.Empty;

    /// <summary>The classification of the object, kept like <see cref="SubjectClassification"/>.</summary>
    [Required]
    [Column("object_classification")]
    public string ObjectClassification { get; set; } = string.Empty;
}

/// <summary>
/// A use case whose rows <c>node</c>, <c>node_property</c>, <c>edge</c> and the graph store hold:
/// the use cases assigned when the union was last brought in line with them.
/// </summary>
[Table("union_use_case")]
public class UnionUseCase
{
    /// <summary>The use case.</summary>
    [Key]
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }
}
