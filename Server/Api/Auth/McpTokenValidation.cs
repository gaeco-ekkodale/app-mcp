// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Api.Endpoints;

using Microsoft.IdentityModel.Tokens;

namespace Gaeco.Mcp.Api.Auth;

/// <summary>
/// Which tokens this service accepts: from the realm's issuer, and issued for this service.
/// </summary>
/// <remarks>
/// Without the audience check every token of the realm would do, including the user token an app
/// server receives from the PluginHost - that server could pass it on and read everything the user
/// sees. A client gets the audience by requesting the client scope <see cref="Scope"/>.
/// </remarks>
public static class McpTokenValidation
{
    /// <summary>
    /// The client scope whose audience mapper puts this service's client id into <c>aud</c>. A
    /// default optional scope of the realm, so every new client - also one created from a Client ID
    /// Metadata Document - can request it.
    /// </summary>
    public const string Scope = "mcp";

    /// <summary>The scopes a client should request, in the metadata and the challenge.</summary>
    public static readonly string[] ScopesSupported = ["openid", "profile", Scope];

    /// <summary>
    /// The accepted audiences: the client id of this service, which the scope <see cref="Scope"/>
    /// puts into <c>aud</c>, and the resource URL, which Keycloak puts there instead when the
    /// feature <c>resource-indicators</c> is on and the client sends <c>resource</c> (RFC 8707).
    /// </summary>
    /// <param name="clientId">The client id of this service (<c>KEYCLOAK_CLIENT_ID</c>).</param>
    /// <param name="publicUrl">The public URL of this server.</param>
    public static string[] Audiences(string clientId, string publicUrl) =>
        [clientId, McpRoutes.ResourceUrl(publicUrl)];

    /// <summary>The validation of an incoming access token.</summary>
    /// <param name="issuer">The issuer the tokens carry.</param>
    /// <param name="audiences">The accepted audiences, see <see cref="Audiences"/>.</param>
    public static TokenValidationParameters Parameters(string issuer, IEnumerable<string> audiences) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateLifetime = true,
        ValidateAudience = true,
        ValidAudiences = audiences,
        NameClaimType = "preferred_username",
        RoleClaimType = "roles"
    };
}
