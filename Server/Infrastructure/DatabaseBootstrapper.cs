// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Infrastructure.Options;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Gaeco.Mcp.Infrastructure;

/// <summary>
/// Runs the migrations and hands the reader role its password.
/// </summary>
public interface IDatabaseBootstrapper
{
    /// <summary>Brings the database up to date. Safe to run on every start.</summary>
    Task RunAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class DatabaseBootstrapper(
    McpDbContext context,
    IOptions<PostgresOptions> postgresOptions,
    ILogger<DatabaseBootstrapper> logger) : IDatabaseBootstrapper
{
    private readonly PostgresOptions _postgres = postgresOptions.Value;

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        // Migrate first, because on an empty server the database does not exist yet and there is
        // nothing to ask the version of. The check still runs before anything can be served.
        await context.Database.MigrateAsync(cancellationToken);
        await EnsureServerVersionAsync(cancellationToken);
        await EnsureSqlFunctionsAsync(cancellationToken);
        await GrantReaderLoginAsync(cancellationToken);

        logger.LogInformation(
            "Database up to date; reader role {Reader} can log in.", PostgresOptions.ReaderRole);
    }

    /// <summary>
    /// Refuses to start on a server older than 15.
    /// </summary>
    /// <remarks>
    /// The failure this guards against is a silent one. Below 15 there is no
    /// <c>security_invoker</c>: the generated views would run with the privileges of their owner,
    /// the policies underneath them would not apply, and the service would answer every question -
    /// some of them with data the caller may not see. A startup error is the only version of this
    /// anybody notices.
    /// <para/>
    /// It runs after the migrations only because the database has to exist before it can be asked
    /// anything. Nothing is served in between.
    /// </remarks>
    private async Task EnsureServerVersionAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_postgres.OwnerConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand("SHOW server_version_num", connection);
        var raw = (string?)await command.ExecuteScalarAsync(cancellationToken);

        if (!int.TryParse(raw, out var version) || version < 150000)
            throw new InvalidOperationException(
                $"This service needs PostgreSQL 15 or newer (found {raw}). Below 15 there is no " +
                "security_invoker, so the row level security under the generated views would not apply.");
    }

    /// <summary>
    /// Installs the SQL functions the generated views and the callers' own statements lean on,
    /// and folds legacy type declarations into the types the casts cover.
    /// </summary>
    /// <remarks>
    /// Two families. The <c>mcp_try_*</c> casts exist because a property value is text typed by a
    /// person or imported from a file, and it does not always parse as what the guideline declared
    /// - latitude arrives declared integer, booleans arrive empty. A bare cast in the view makes
    /// the first such value take the whole view down; these return NULL for it instead, so one bad
    /// value costs one cell rather than a classification.
    /// <para/>
    /// The helpers - <c>mcp_ancestors</c>, <c>mcp_distance_km</c> - exist because some phrases a
    /// model reliably needs are SQL it reliably gets wrong: a recursive walk up the containment
    /// chain, the haversine formula. A function turns each into a word. They run as the caller
    /// (SECURITY INVOKER is the default), so the row level security applies inside them exactly as
    /// it does outside.
    /// <para/>
    /// <c>CREATE OR REPLACE</c> at every start rather than a migration, so the functions and the
    /// views that call them can never drift apart: whatever version of the generator runs is the
    /// version that just installed its functions.
    /// </remarks>
    private async Task EnsureSqlFunctionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_postgres.OwnerConnectionString);
        await connection.OpenAsync(cancellationToken);

        // timestamptz reads the session time zone, so its function is STABLE where the others are
        // IMMUTABLE. Declaring it immutable would be a lie Postgres believes.
        const string functions = """
            CREATE OR REPLACE FUNCTION mcp_try_numeric(value text) RETURNS numeric
            LANGUAGE plpgsql IMMUTABLE PARALLEL SAFE AS $fn$
            BEGIN
              RETURN value::numeric;
            EXCEPTION WHEN others THEN
              RETURN NULL;
            END $fn$;

            CREATE OR REPLACE FUNCTION mcp_try_boolean(value text) RETURNS boolean
            LANGUAGE plpgsql IMMUTABLE PARALLEL SAFE AS $fn$
            BEGIN
              RETURN value::boolean;
            EXCEPTION WHEN others THEN
              RETURN NULL;
            END $fn$;

            CREATE OR REPLACE FUNCTION mcp_try_timestamptz(value text) RETURNS timestamptz
            LANGUAGE plpgsql STABLE PARALLEL SAFE AS $fn$
            BEGIN
              RETURN value::timestamptz;
            EXCEPTION WHEN others THEN
              RETURN NULL;
            END $fn$;

            -- Everything above a node: the room it stands in, the storey, the building, the
            -- address - every relation in this data points from container to contained, so "up"
            -- is following edges backwards. Depth 1 is the immediate container. The walk stops at
            -- ten levels, which is beyond any chain the ontologies state, and cycles cost nothing
            -- because UNION never expands the same (node, depth) twice.
            --
            -- SECURITY INVOKER (the default), and load-bearing here: the edge and node policies
            -- apply inside the walk, so a container the caller may not see ends the chain rather
            -- than appearing in it.
            CREATE OR REPLACE FUNCTION mcp_ancestors(start_id uuid)
            RETURNS TABLE(id uuid, name text, classification text, depth int)
            LANGUAGE sql STABLE AS $fn$
              WITH RECURSIVE up(id, depth) AS (
                  SELECT e.subject_id, 1
                    FROM edge e
                   WHERE e.object_id = start_id
                UNION
                  SELECT e.subject_id, u.depth + 1
                    FROM up u
                    JOIN edge e ON e.object_id = u.id
                   WHERE u.depth < 10
              )
              SELECT n.id, n.name, n.classification_identifier, m.depth
                FROM (SELECT up.id, MIN(up.depth) AS depth FROM up GROUP BY up.id) m
                JOIN node n ON n.id = m.id
               ORDER BY m.depth, n.name
            $fn$;

            -- Great-circle distance in kilometres, for "within 10 km of" questions. The haversine
            -- formula is exactly the SQL a model gets subtly wrong when writing it by hand.
            CREATE OR REPLACE FUNCTION mcp_distance_km(
                lat1 numeric, lon1 numeric, lat2 numeric, lon2 numeric)
            RETURNS numeric
            LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $fn$
              SELECT (6371.0088 * 2 * asin(least(1.0, sqrt(
                       pow(sin(radians(lat2 - lat1) / 2), 2)
                       + cos(radians(lat1)) * cos(radians(lat2))
                         * pow(sin(radians(lon2 - lon1) / 2), 2)))))::numeric
            $fn$;
            """;

        await using (var install = new NpgsqlCommand(functions, connection))
        {
            await install.ExecuteNonQueryAsync(cancellationToken);
        }

        // Integer types map to numeric. A view generated from a row still saying integer would cast
        // a latitude to integer; the next guideline event about the classification rewrites it anyway.
        await using var normalize = new NpgsqlCommand(
            "UPDATE classification_property SET data_type = 'numeric' " +
            "WHERE data_type IN ('integer', 'bigint')", connection);

        await normalize.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Gives the reader role a login and the configured password.
    /// </summary>
    /// <remarks>
    /// Outside the migrations on purpose. A migration describes the shape of the database, and a
    /// password is not a shape - putting it there would mean the credential is only as private as
    /// the source tree, and that rotating it is a schema change.
    /// </remarks>
    private async Task GrantReaderLoginAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_postgres.OwnerConnectionString);
        await connection.OpenAsync(cancellationToken);

        // Two steps, because ALTER ROLE takes no parameters and a password cannot be interpolated
        // by hand. Postgres builds the statement with format(%L), which quotes the value properly;
        // the role name is a compile-time constant and needs no quoting.
        await using var build = new NpgsqlCommand(
            $"SELECT format('ALTER ROLE {PostgresOptions.ReaderRole} WITH LOGIN PASSWORD %L', @password)",
            connection);

        build.Parameters.AddWithValue("password", _postgres.ReaderPassword);

        var statement = (string?)await build.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("Postgres returned no ALTER ROLE statement.");

        await using var apply = new NpgsqlCommand(statement, connection);
        await apply.ExecuteNonQueryAsync(cancellationToken);
    }
}
