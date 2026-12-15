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
/// Resolves the <c>$A</c> placeholders a model writes into the temporary tables they stand for.
/// </summary>
/// <remarks>
/// A placeholder is only ever replaced by a table name this server minted, looked up in the
/// handles of this session. An unknown name is refused rather than passed through, so nothing a
/// model invents reaches the statement text.
/// </remarks>
public static partial class HandleReference
{
    /// <summary>
    /// Replaces every placeholder in <paramref name="sql"/> with the table of the handle it names.
    /// </summary>
    /// <param name="sql">The statement as the model wrote it.</param>
    /// <param name="handles">The handles of the session, keyed by the name the model writes.</param>
    /// <param name="rewritten">The statement with the placeholders resolved.</param>
    /// <param name="error">Which placeholder could not be resolved.</param>
    /// <returns><c>true</c> when every placeholder resolved.</returns>
    public static bool TryResolve(
        string sql,
        IReadOnlyDictionary<string, Handle> handles,
        out string rewritten,
        out string error)
    {
        var unknown = new List<string>();

        rewritten = Placeholder().Replace(sql, match =>
        {
            var name = match.Groups[1].Value;

            if (handles.TryGetValue(name, out var handle))
                return $"(SELECT * FROM {handle.TableName})";

            unknown.Add(name);
            return match.Value;
        });

        if (unknown.Count == 0)
        {
            error = string.Empty;
            return true;
        }

        var known = handles.Count == 0
            ? "none are open in this session"
            : "open handles: " + string.Join(", ", handles.Keys.Order());

        error = $"Unknown result set {string.Join(", ", unknown.Distinct().Select(n => "$" + n))} - {known}.";
        return false;
    }

    /// <summary>The names a handle may be given. Letters and digits, because they go into a table name.</summary>
    /// <param name="name">The candidate name.</param>
    public static bool IsValidName(string name) => HandleName().IsMatch(name);

    [GeneratedRegex(@"\$([A-Za-z][A-Za-z0-9]{0,15})\b")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,15}$")]
    private static partial Regex HandleName();
}
