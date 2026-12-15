// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.RegularExpressions;

namespace Gaeco.Mcp.Domain.Query;

/// <summary>
/// A cheap sanity check on a statement before it is sent to Postgres.
/// </summary>
/// <remarks>
/// Explicitly not the thing that makes this service read-only. That is the <c>mcp_reader</c> role,
/// which holds no write privilege on any table, in a transaction opened read-only - a guarantee
/// the database enforces and no parser here can weaken. What this class buys is a legible error a
/// moment earlier: "one statement at a time" reads better to a model than a permission error from
/// a connection it cannot see.
/// <para/>
/// Treating it as the security boundary would be a mistake. A parser that has to decide what SQL
/// means is a parser that can be talked into being wrong, and the whole point of putting the
/// boundary in the database is that nothing has to argue with the text.
/// </remarks>
public static partial class StatementGuard
{
    /// <summary>Checks that a statement is a single read.</summary>
    /// <param name="sql">The statement as the model wrote it.</param>
    /// <param name="error">What is wrong with it, phrased for the model to act on.</param>
    /// <returns><c>true</c> when the statement may be sent on.</returns>
    public static bool IsSingleRead(string sql, out string error)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            error = "The query is empty.";
            return false;
        }

        var stripped = StripLiteralsAndComments(sql).Trim();

        if (stripped.TrimEnd(';', ' ', '\r', '\n', '\t').Contains(';'))
        {
            error = "Send one statement at a time; this one contains more than one.";
            return false;
        }

        if (!LeadingKeyword().IsMatch(stripped))
        {
            error = "Only SELECT and WITH are accepted. This server reads; it never writes.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Blanks out string literals, quoted identifiers and comments, so that a semicolon inside a
    /// value is not mistaken for the end of a statement.
    /// </summary>
    /// <remarks>
    /// Blanking rather than removing, so that positions in the result still line up with the
    /// original - an error message that points at a column should point at the right one.
    /// </remarks>
    private static string StripLiteralsAndComments(string sql)
    {
        var chars = sql.ToCharArray();
        var i = 0;

        while (i < chars.Length)
        {
            var c = chars[i];

            if (c == '\'' || c == '"')
            {
                var quote = c;
                chars[i++] = ' ';
                while (i < chars.Length)
                {
                    var inner = chars[i];
                    chars[i++] = ' ';
                    if (inner != quote)
                        continue;

                    // A doubled quote is an escaped one and does not close the literal.
                    if (i < chars.Length && chars[i] == quote)
                    {
                        chars[i++] = ' ';
                        continue;
                    }

                    break;
                }

                continue;
            }

            if (c == '-' && i + 1 < chars.Length && chars[i + 1] == '-')
            {
                while (i < chars.Length && chars[i] != '\n')
                    chars[i++] = ' ';
                continue;
            }

            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
            {
                while (i < chars.Length && !(chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/'))
                    chars[i++] = ' ';

                for (var k = 0; k < 2 && i < chars.Length; k++)
                    chars[i++] = ' ';

                continue;
            }

            i++;
        }

        return new string(chars);
    }

    [GeneratedRegex(@"^\s*(select|with)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingKeyword();
}
