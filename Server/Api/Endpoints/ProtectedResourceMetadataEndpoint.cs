// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json.Serialization;

using FastEndpoints;

using Gaeco.Mcp.Api.Auth;
using Gaeco.Mcp.Api.Options;

using Microsoft.Extensions.Options;

namespace Gaeco.Mcp.Api.Endpoints;

/// <summary>
/// RFC 9728: the protected resource metadata, i.e. where to authenticate for this resource.
/// </summary>
public sealed class ProtectedResourceMetadata
{
    /// <summary>The MCP endpoint this document describes.</summary>
    [JsonPropertyName("resource")]
    public required string Resource { get; init; }

    /// <summary>The issuers a client may obtain a token from.</summary>
    [JsonPropertyName("authorization_servers")]
    public required string[] AuthorizationServers { get; init; }

    /// <summary>How the token is presented.</summary>
    [JsonPropertyName("bearer_methods_supported")]
    public required string[] BearerMethodsSupported { get; init; }

    /// <summary>The scopes a client should ask for; <c>mcp</c> puts this service into <c>aud</c>.</summary>
    [JsonPropertyName("scopes_supported")]
    public required string[] ScopesSupported { get; init; }
}

/// <summary>
/// Serves the protected resource metadata. Unauthenticated by necessity - it is what an
/// unauthenticated client reads in order to become an authenticated one.
/// </summary>
/// <remarks>
/// <c>resource</c> names the endpoint, not the host. A client checks that the document describes
/// the server it is actually talking to, and a document claiming to describe the host while the
/// endpoint is /mcp does not match.
/// </remarks>
public sealed class ProtectedResourceMetadataEndpoint(
    IOptions<McpOptions> mcp,
    IOptions<KeycloakOptions> keycloak) : EndpointWithoutRequest<ProtectedResourceMetadata>
{
    /// <inheritdoc />
    public override void Configure()
    {
        Get(
            // The spec-derived path, which is where a client looks first.
            McpRoutes.ResourceMetadataPath + McpRoutes.McpPath,
            // And the bare one, because clients that assume the resource is the whole host ask
            // there instead. Two routes are cheaper than finding out which assumption a given
            // client made.
            McpRoutes.ResourceMetadataPath);
        AllowAnonymous();
    }

    /// <inheritdoc />
    public override Task HandleAsync(CancellationToken ct) =>
        Send.OkAsync(new ProtectedResourceMetadata
        {
            Resource = McpRoutes.ResourceUrl(mcp.Value.PublicUrl),
            AuthorizationServers = [keycloak.Value.PublicAuthority],
            BearerMethodsSupported = ["header"],
            ScopesSupported = McpTokenValidation.ScopesSupported
        }, ct);
}
