// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Api.Options;

/// <summary>
/// A shortcut for working on this service without Keycloak.
/// </summary>
/// <remarks>
/// It is refused outside the Development environment - not warned about, refused: the service
/// will not start. A switch that turns authentication off is only safe if it is impossible to
/// leave on by accident, and a warning in a log nobody reads is not impossible.
/// </remarks>
public class DevelopmentOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Development";

    /// <summary>
    /// Accept every request as <see cref="Subject"/> with <see cref="UserGroupIds"/>, without a token.
    /// </summary>
    /// <remarks>
    /// It skips authentication, not authorisation. The groups below are still resolved into the
    /// same lens, the same row level security still applies, and a group with no
    /// rights still sees nothing - so what you are testing is the real thing minus Keycloak.
    /// </remarks>
    public bool BypassAuthentication { get; set; }

    /// <summary>Who the bypass claims to be.</summary>
    public string Subject { get; set; } = "development";

    /// <summary>The Keycloak group identifiers the bypass claims to hold.</summary>
    public List<Guid> UserGroupIds { get; set; } = [];
}
