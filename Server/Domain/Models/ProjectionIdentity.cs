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
/// Identifies this copy of the projection, so that a fresh or restored database starts in step with
/// the graph store.
/// </summary>
/// <remarks>
/// Every reader keeps its position in this database, so an empty database replays every topic.
/// ArcadeDB is outside it: without this row a fresh database would be rebuilt beside a graph store
/// that still holds the previous run. A database without the row is cleared together with the graph
/// store, and the row is minted.
/// </remarks>
[Table("projection_identity")]
public class ProjectionIdentity
{
    /// <summary>The identifier. One row, minted the first time the service starts against a database.</summary>
    [Key]
    [Column("id")]
    public Guid Id { get; set; }

    /// <summary>When this copy of the projection was started.</summary>
    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }
}
