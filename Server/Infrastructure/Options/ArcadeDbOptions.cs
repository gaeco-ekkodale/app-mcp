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

namespace Gaeco.Mcp.Infrastructure.Options;

/// <summary>
/// How to reach ArcadeDB.
/// </summary>
/// <remarks>
/// Over the HTTP API rather than the Gremlin Server port the InstanceService uses, and for one
/// reason: the Gremlin endpoint speaks Gremlin. Traversals here are written in Cypher, which models
/// have seen far more of, and ArcadeDB accepts Cypher only over HTTP.
/// </remarks>
public class ArcadeDbOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "ArcadeDb";

    /// <summary>The host running ArcadeDB.</summary>
    [Required]
    public string Host { get; set; } = "localhost";

    /// <summary>The HTTP API port.</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 2480;

    /// <summary>Whether the connection is TLS.</summary>
    public bool UseSsl { get; set; }

    /// <summary>The database to work in.</summary>
    [Required]
    public string Database { get; set; } = string.Empty;

    /// <summary>The login.</summary>
    [Required]
    public string User { get; set; } = string.Empty;

    /// <summary>The password of that login.</summary>
    [Required]
    public string Password { get; set; } = string.Empty;

    /// <summary>How long a traversal may run before it is abandoned.</summary>
    [Range(1, 300)]
    public int CommandTimeoutSeconds { get; set; } = 30;

    /// <summary>The base address of the HTTP API.</summary>
    public Uri BaseAddress => new($"{(UseSsl ? "https" : "http")}://{Host}:{Port}/");
}
