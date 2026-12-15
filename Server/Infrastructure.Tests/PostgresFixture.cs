// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Infrastructure;
using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Gaeco.Mcp.Infrastructure.Tests;

/// <summary>
/// A real PostgreSQL (15 or newer; CI runs 18) to run the migrations and the policies against.
/// </summary>
/// <remarks>
/// Real, and not an in-memory provider, because the things worth testing here do not exist in one:
/// row level security, <c>security_invoker</c>, temporary tables, <c>ON CONFLICT</c>. A test that
/// passed against an in-memory database would prove nothing about the property this service is
/// built around.
/// <para/>
/// Point <c>MCP_TEST_POSTGRES</c> at a server to enable these tests; they skip without one rather
/// than failing, so an ordinary build does not need a database. In CI it should always be set.
/// <code>
/// docker run --rm -d -p 55432:5432 -e POSTGRES_PASSWORD=test -e POSTGRES_USER=mcp -e POSTGRES_DB=mcp postgres:18
/// $env:MCP_TEST_POSTGRES = "Host=localhost;Port=55432;Database=mcp;Username=mcp;Password=test"
/// </code>
/// </remarks>
public class PostgresFixture : IAsyncLifetime
{
    private string? _connectionString;

    /// <summary>Whether a server was configured. Tests skip themselves when it was not.</summary>
    public bool Available => _connectionString is not null;

    /// <summary>The owner connection string.</summary>
    public string ConnectionString =>
        _connectionString ?? throw new InvalidOperationException("No test database configured.");

    /// <summary>The options the bootstrapper and the reader session are built from.</summary>
    public PostgresOptions Options { get; private set; } = new();

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        var configured = Environment.GetEnvironmentVariable("MCP_TEST_POSTGRES");

        if (string.IsNullOrWhiteSpace(configured))
            return;

        var builder = new NpgsqlConnectionStringBuilder(configured);

        Options = new PostgresOptions
        {
            Host = builder.Host ?? "localhost",
            Port = builder.Port,
            Database = builder.Database ?? "mcp",
            User = builder.Username ?? "mcp",
            Password = builder.Password ?? string.Empty,
            ReaderPassword = "reader-" + Guid.NewGuid().ToString("N")[..8]
        };

        _connectionString = Options.OwnerConnectionString;

        await using var context = CreateContext();

        // A clean slate per run. The migrations are idempotent, but the seeded rows are not, and a
        // rights test that reads someone else's leftovers proves nothing.
        await context.Database.EnsureDeletedAsync();

        var bootstrapper = new DatabaseBootstrapper(
            context,
            new OptionsWrapper<PostgresOptions>(Options),
            NullLogger<DatabaseBootstrapper>.Instance);

        await bootstrapper.RunAsync();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>A context on the owner connection.</summary>
    public McpDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<McpDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new McpDbContext(options);
    }

    /// <summary>Runs a statement as the owner.</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>Shares one database across the tests in this collection.</summary>
[CollectionDefinition("postgres")]
public class PostgresCollection : ICollectionFixture<PostgresFixture>;
