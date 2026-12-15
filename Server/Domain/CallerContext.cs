// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Mcp.Domain;

/// <summary>
/// Who is asking, and through which lens.
/// </summary>
/// <remarks>
/// Every value here comes from the access token or from the session, never from the text of a
/// query. That is the point of the type: a model can write any SQL it likes, but it cannot write
/// itself a different set of user groups or a use case it was not granted.
/// </remarks>
/// <param name="Subject">The <c>sub</c> claim - who the caller is.</param>
/// <param name="SessionId">
/// The MCP session. Handles and the chosen use case hang off this, so two conversations by the
/// same person do not share intermediate results.
/// </param>
/// <param name="UserGroupIds">
/// The Keycloak group GUIDs of the caller, resolved from the <c>groups</c> claim. The row level
/// security policies read this as an array.
/// </param>
/// <param name="UseCaseId">
/// The use case chosen for this session, or <c>null</c> before one has been chosen. A null lens
/// makes every row invisible rather than every row visible - a tool that forgets to set it returns
/// nothing, which is the direction an error of this kind should fail in.
/// </param>
public sealed record CallerContext(
    string Subject,
    string SessionId,
    IReadOnlyList<Guid> UserGroupIds,
    Guid? UseCaseId);
