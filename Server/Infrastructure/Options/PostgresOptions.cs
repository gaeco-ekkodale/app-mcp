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
/// How to reach Postgres - twice.
/// </summary>
/// <remarks>
/// Two logins, and they must not be confused. The ingest connects as the owner and writes past the
/// row level security policies, because it is the owner. Every tool connects as
/// <see cref="ReaderRole"/>, which owns nothing, holds no write privilege, and is therefore subject
/// to them. Pointing the tools at the owner would switch the entire rights model off without
/// anything failing.
/// <para/>
/// The server must be PostgreSQL 15 or newer. <c>security_invoker</c> is what makes the policies
/// apply underneath the generated views, and it does not exist before 15; without it the service
/// would answer every question, and some of them with data the caller may not see.
/// </remarks>
public class PostgresOptions
{
    /// <summary>The configuration section.</summary>
    public const string Postgres = "Postgres";

    /// <summary>
    /// The reader login.
    /// </summary>
    /// <remarks>
    /// A constant rather than a setting. The row level security policies name this role, and they
    /// live in a migration; a configurable name would be one where a deployment could end up with
    /// policies that match nobody - which fails by showing nothing, or, with the wrong login, by
    /// showing everything.
    /// </remarks>
    public const string ReaderRole = "mcp_reader";

    /// <summary>The database host.</summary>
    [RegularExpression(@"^(localhost|[a-zA-Z0-9.-]+)$", ErrorMessage = "Value for {0} must be a valid host.")]
    public string Host { get; set; } = "localhost";

    /// <summary>The database port.</summary>
    [Range(1, 65535, ErrorMessage = "Value for {0} must be between {1} and {2}.")]
    public int Port { get; set; } = 5432;

    /// <summary>The database name.</summary>
    [Required]
    public string Database { get; set; } = "postgres";

    /// <summary>The owner login, used by the ingest and by the migrations.</summary>
    [Required]
    public string User { get; set; } = string.Empty;

    /// <summary>The password of the owner login.</summary>
    [Required]
    public string Password { get; set; } = string.Empty;

    /// <summary>The password given to the reader login at startup.</summary>
    [Required]
    public string ReaderPassword { get; set; } = string.Empty;

    /// <summary>The connection string of the owner login.</summary>
    /// <remarks>
    /// GSS encryption is off: Npgsql 10 tries it by default, but the Ubuntu based .NET 10 image ships
    /// no libgssapi_krb5 and the Postgres containers do not offer GSS.
    /// </remarks>
    public string OwnerConnectionString =>
        $"Host={Host};Port={Port};Database={Database};Username={User};Password={Password};GSS Encryption Mode=Disable";

    /// <summary>
    /// The connection string of the reader login.
    /// </summary>
    /// <remarks>
    /// Pooling is off. A session pins one connection for as long as its handles live, and a pooled
    /// connection handed back between calls would take the temporary tables with it.
    /// </remarks>
    public string ReaderConnectionString =>
        $"Host={Host};Port={Port};Database={Database};Username={ReaderRole};Password={ReaderPassword};Pooling=false;GSS Encryption Mode=Disable";
}
