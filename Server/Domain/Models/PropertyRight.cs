// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Domain.Models;

/// <summary>
/// What a user group may do with a property under one use case, as <c>visible_property</c> stores
/// it. The access events carry the rights as <c>Read</c> and <c>Write</c>; the rebuild of
/// <c>visible_property</c> maps them to these numbers.
/// </summary>
/// <remarks>
/// <see cref="Write"/> implies reading. This service never writes, so both non-zero values let a
/// property through and <see cref="None"/> is expressed by the absence of a row rather than by a
/// row carrying it. The smaller non-zero number is the stronger right.
/// </remarks>
public enum PropertyRight
{
    /// <summary>No access.</summary>
    None = 0,

    /// <summary>Write access, which includes reading.</summary>
    Write = 1,

    /// <summary>Read access.</summary>
    Read = 2
}
