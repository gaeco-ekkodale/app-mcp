// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using System.Text;

namespace Gaeco.Mcp.Domain.Schema;

/// <summary>
/// Turns datacat URIs and guideline names into identifiers a model can type.
/// </summary>
/// <remarks>
/// This is the one thing the schema tables contribute that neither the guideline nor the ontology
/// holds. <c>https://ibpdi.datacat.org/class/Building</c> is not something anybody writes in a
/// WHERE clause; <c>v_building</c> is.
/// <para/>
/// Pure and deterministic: the same guideline produces the same names on every run, so a model
/// that learned a column in one conversation finds it in the next.
/// </remarks>
public static class SqlNaming
{
    /// <summary>Postgres truncates identifiers at 63 bytes; names are cut before it does.</summary>
    internal const int MaxIdentifierLength = 63;

    /// <summary>The view over one classification, for example <c>v_building</c>.</summary>
    /// <param name="classificationIdentifier">The datacat class URI.</param>
    public static string ClassificationView(string classificationIdentifier) =>
        Prefixed("v_", LocalName(classificationIdentifier));

    /// <summary>The view over one relation, for example <c>r_has_address</c>.</summary>
    /// <param name="propertyUri">The object property URI.</param>
    public static string RelationView(string propertyUri) =>
        Prefixed("r_", LocalName(propertyUri));

    /// <summary>
    /// The label one relation is traversed under in the graph, for example <c>hasAddress</c>.
    /// </summary>
    /// <remarks>
    /// A URI is not something a caller can write between the square brackets of a traversal, so
    /// the local name is minted as one. It is kept in the catalogue rather than derived twice: the
    /// ingest creates the edge under this name and <c>describe_schema</c> hands the same name to
    /// the model, and the two have to agree.
    /// </remarks>
    /// <param name="propertyUri">The object property URI.</param>
    public static string EdgeType(string propertyUri)
    {
        var cleaned = new string(LocalName(propertyUri)
            .Where(c => char.IsLetterOrDigit(c) || c == '_')
            .ToArray());

        return Truncate(cleaned.Length > 0 && char.IsLetter(cleaned[0]) ? cleaned : "rel_" + cleaned);
    }

    /// <summary>The column one property appears under, for example <c>gross_floor_area</c>.</summary>
    /// <param name="propertyIdentifier">The property identifier.</param>
    /// <param name="displayName">The name from the guideline, used when the identifier is opaque.</param>
    public static string Column(string propertyIdentifier, string? displayName)
    {
        var local = LocalName(propertyIdentifier);

        // Judged before snaking: snaking a GUID turns it into something that no longer parses as
        // one, and the check would then pass on exactly the names it exists to catch.
        if (!LooksMeaningful(local) && Snake(displayName ?? string.Empty) is { Length: > 0 } fromName)
            return Truncate(fromName);

        return Truncate(Snake(local));
    }

    /// <summary>The column naming one end of a relation, for example <c>building_id</c>.</summary>
    /// <param name="classificationIdentifier">The classification at that end.</param>
    public static string EndpointColumn(string classificationIdentifier) =>
        Truncate(Snake(LocalName(classificationIdentifier)) + "_id");

    /// <summary>
    /// The SQL type a text value is cast to in the generated view.
    /// </summary>
    /// <remarks>
    /// The cast is what lets a model write <c>WHERE gross_floor_area &gt; 4000</c> and have it mean
    /// what it says, rather than comparing numbers as text - the weakness the federated query in
    /// the InstanceService runs into today.
    /// <para/>
    /// An unknown storage type falls back to <c>text</c>. A wrong cast would make a view fail to
    /// build and take a whole classification with it; text is merely less useful.
    /// <para/>
    /// Integer storage types are mapped to <c>numeric</c> rather than <c>integer</c>, because the
    /// declaration and the data do not always agree: the guideline in front of this service declares
    /// latitude and longitude as integers, and the values are decimals. A numeric column answers
    /// every query an integer column would - and it answers with 37.88 rather than with nothing.
    /// </remarks>
    /// <param name="storageType">The <c>StorageType</c> of the guideline property.</param>
    public static string DataType(string? storageType) => storageType?.ToLowerInvariant() switch
    {
        "real" or "double" or "decimal" or "float" => "numeric",
        "integer" or "int" or "long" => "numeric",
        "boolean" or "bool" => "boolean",
        "datetime" or "date" or "timestamp" => "timestamptz",
        _ => "text"
    };

    /// <summary>The last segment of a URI, which is the part that carries the meaning.</summary>
    private static string LocalName(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return string.Empty;

        var cut = uri.LastIndexOfAny(['/', '#', ':']);
        return cut >= 0 && cut < uri.Length - 1 ? uri[(cut + 1)..] : uri;
    }

    /// <summary>Converts <c>GrossFloorArea</c> or <c>gross floor area</c> into <c>gross_floor_area</c>.</summary>
    private static string Snake(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        var previousWasLower = false;

        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (char.IsUpper(c) && previousWasLower)
                    builder.Append('_');

                builder.Append(char.ToLowerInvariant(c));
                previousWasLower = char.IsLower(c) || char.IsDigit(c);
                continue;
            }

            if (builder.Length > 0 && builder[^1] != '_')
                builder.Append('_');

            previousWasLower = false;
        }

        var result = builder.ToString().Trim('_');

        // An identifier may not start with a digit.
        return result.Length > 0 && char.IsDigit(result[0]) ? "p_" + result : result;
    }

    private static string Prefixed(string prefix, string name)
    {
        var snake = Snake(name);
        return Truncate(prefix + (snake.Length > 0 ? snake : "unnamed"));
    }

    /// <summary>Whether a local name says anything, or is a GUID wearing a hat.</summary>
    private static bool LooksMeaningful(string name) =>
        name.Length > 0
        && !Guid.TryParse(name, out _)
        && name.Any(char.IsLetter);

    internal static string Truncate(string value, int max = MaxIdentifierLength) =>
        value.Length <= max ? value : value[..max].TrimEnd('_');
}

/// <summary>
/// Hands out identifiers, appending a counter when a name has already been used.
/// </summary>
/// <remarks>
/// Two classifications whose URIs end in the same word are not unheard of. Without this the second
/// one would silently replace the view of the first.
/// <para/>
/// The counter per base name is kept rather than rediscovered. Probing from <c>_2</c> upwards on
/// every call is quadratic in the number of collisions, which is invisible at the handful an
/// ontology like IBPDI produces and fatal at the two hundred thousand IFC produces: the ingest
/// stops making progress and pins a core while doing it. Resuming where the last collision left
/// off makes each call constant.
/// </remarks>
public sealed class UniqueNames
{
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _nextSuffix = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="name"/> has already been handed out.</summary>
    /// <param name="name">The name to check.</param>
    public bool Contains(string name) => _taken.Contains(name);

    /// <summary>Hands out <paramref name="candidate"/>, or the first free variant of it.</summary>
    /// <param name="candidate">The name as minted.</param>
    public string Take(string candidate)
    {
        if (_taken.Add(candidate))
            return candidate;

        var suffix = _nextSuffix.TryGetValue(candidate, out var next) ? next : 2;

        while (true)
        {
            var counter = suffix.ToString(CultureInfo.InvariantCulture);
            var attempt = SqlNaming.Truncate(candidate, SqlNaming.MaxIdentifierLength - counter.Length - 1)
                          + "_" + counter;

            suffix++;

            if (!_taken.Add(attempt))
                continue;

            _nextSuffix[candidate] = suffix;
            return attempt;
        }
    }
}
