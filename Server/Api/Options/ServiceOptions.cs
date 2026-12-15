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

namespace Gaeco.Mcp.Api.Options;

/// <summary>Keycloak, as the issuer of the tokens this service accepts.</summary>
public class KeycloakOptions
{
    /// <summary>The configuration section.</summary>
    public const string Keycloak = "Keycloak";

    /// <summary>The Keycloak base URL.</summary>
    [Required]
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>The realm.</summary>
    [Required]
    public string Realm { get; set; } = string.Empty;

    /// <summary>
    /// The realm URL as a client outside Docker reaches it. Defaults to <see cref="ServerUrl"/>.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="ServerUrl"/> because the two are not the same address behind a
    /// container network, and confusing them breaks the login in a way that looks like a Keycloak
    /// problem. <see cref="ServerUrl"/> is how this service reaches Keycloak - container to
    /// container - to fetch the signing keys. This is the issuer in the tokens
    /// that arrive, and the address published in the protected resource metadata, which a client
    /// on someone's laptop has to be able to open.
    /// </remarks>
    public string? Authority { get; set; }

    /// <summary>The issuer tokens are expected to carry, and the one clients are sent to.</summary>
    public string PublicAuthority =>
        string.IsNullOrWhiteSpace(Authority)
            ? $"{ServerUrl.TrimEnd('/')}/realms/{Realm}"
            : Authority.TrimEnd('/');

    /// <summary>Where this service fetches the signing keys from, container to container.</summary>
    public string MetadataAddress =>
        $"{ServerUrl.TrimEnd('/')}/realms/{Realm}/.well-known/openid-configuration";
}

/// <summary>
/// What this server tells an MCP client about itself.
/// </summary>
public class McpOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Mcp";

    /// <summary>
    /// The public URL of this server.
    /// </summary>
    /// <remarks>
    /// Sent in the protected resource metadata and in the <c>WWW-Authenticate</c> header, so it has
    /// to be the address the client reached rather than the container it landed in. Behind Traefik
    /// that is not the same thing.
    /// </remarks>
    [Required]
    public string PublicUrl { get; set; } = string.Empty;

    /// <summary>The name the server introduces itself with.</summary>
    public string ServerName { get; set; } = "gaeco";

    /// <summary>
    /// What the server tells a model about itself before any tool is called.
    /// </summary>
    public string Instructions { get; set; } =
        "This server answers questions about building data. Start with list_use_cases and choose " +
        "one: the choice is the lens for the whole conversation and decides what is visible. " +
        "Then call describe_schema, which gives you the views, columns and relations you are " +
        "allowed to use - and only those. Write queries against the names it returns. " +
        "It reads; it never writes.";
}
