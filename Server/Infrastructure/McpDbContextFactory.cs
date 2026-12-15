// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Builds a context for <c>dotnet ef</c>, so migrations can be added without starting the service.
/// </summary>
/// <remarks>
/// The connection string here is only ever used to decide what SQL to generate, never to reach a
/// running database - adding a migration does not connect. <c>MCP_MIGRATION_CONNECTION</c>
/// overrides it for <c>dotnet ef database update</c>, which does.
/// <para/>
/// See <c>How-to-migrate.md</c> beside this file.
/// </remarks>
public class McpDbContextFactory : IDesignTimeDbContextFactory<McpDbContext>
{
    private const string Fallback =
        "Host=localhost;Port=5432;Database=mcp;Username=postgres;Password=postgres";

    /// <inheritdoc />
    public McpDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("MCP_MIGRATION_CONNECTION") ?? Fallback;

        var options = new DbContextOptionsBuilder<McpDbContext>()
            .UseNpgsql(connection)
            .Options;

        return new McpDbContext(options);
    }
}
