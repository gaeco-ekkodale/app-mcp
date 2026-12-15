// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Api.Endpoints;

/// <summary>
/// The endpoint, and the two addresses that have to agree with it.
/// </summary>
/// <remarks>
/// RFC 9728 does not put the resource metadata at a fixed place: for a resource with a path, the
/// well-known segment is inserted before that path. So a resource at /mcp is described at
/// /.well-known/oauth-protected-resource/mcp, and a client following the spec asks there first.
/// Serving only the bare path is a 404 at the first step of the discovery chain.
/// </remarks>
public static class McpRoutes
{
    /// <summary>The MCP endpoint.</summary>
    public const string McpPath = "/mcp";

    /// <summary>The well-known prefix of the protected resource metadata.</summary>
    public const string ResourceMetadataPath = "/.well-known/oauth-protected-resource";

    /// <summary>The address of the MCP endpoint as a client reaches it.</summary>
    /// <param name="publicUrl">The public URL of this server.</param>
    public static string ResourceUrl(string publicUrl) => publicUrl.TrimEnd('/') + McpPath;

    /// <summary>The spec-derived address of the protected resource metadata.</summary>
    /// <param name="publicUrl">The public URL of this server.</param>
    public static string ResourceMetadataUrl(string publicUrl) =>
        publicUrl.TrimEnd('/') + ResourceMetadataPath + McpPath;
}
