// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Mcp.Domain.Schema;

namespace Gaeco.Mcp.Api.Services;

/// <summary>
/// The last of the three layers: a check on the rows on their way out.
/// </summary>
/// <remarks>
/// It is a cross-check, not the guard. By the time a row gets here it has already passed the row
/// level security, which is what actually decides visibility - and which, unlike this, also covers
/// the cases a filter on the result cannot see: a <c>count(*)</c> has no columns to inspect, and a
/// <c>WHERE</c> on a forbidden property leaks through which rows come back rather than through
/// what is in them.
/// <para/>
/// So the number this reports should always be zero. It is surfaced rather than swallowed for
/// exactly that reason: a value other than zero is a defect in the layer underneath, and the only
/// way anyone finds out is if it is visible.
/// </remarks>
public interface IResultFilter
{
    /// <summary>
    /// Blanks any column the caller is not entitled to.
    /// </summary>
    /// <param name="vocabulary">The column names the caller may read, and the ones this schema has.</param>
    /// <param name="useCaseId">The lens, for the log line if this ever fires.</param>
    /// <param name="columns">The columns the query returned.</param>
    /// <param name="rows">The rows, modified in place.</param>
    /// <returns>How many values were blanked. Expected to be zero.</returns>
    int Apply(
        ColumnVocabulary vocabulary,
        Guid useCaseId,
        IReadOnlyList<string> columns,
        List<IReadOnlyList<object?>> rows);
}

/// <inheritdoc />
public class ResultFilter(ILogger<ResultFilter> logger) : IResultFilter
{
    /// <inheritdoc />
    public int Apply(
        ColumnVocabulary vocabulary,
        Guid useCaseId,
        IReadOnlyList<string> columns,
        List<IReadOnlyList<object?>> rows)
    {
        if (rows.Count == 0 || columns.Count == 0)
            return 0;

        // Only columns that look like a property of this schema are judged. An aggregate or an
        // alias the model invented is not a property and is not this layer's business - the layer
        // that decides whether an aggregate is allowed to exist is the one underneath.
        var permitted = vocabulary.Permitted;
        var known = vocabulary.Known;

        var suspect = new List<int>();

        for (var i = 0; i < columns.Count; i++)
        {
            if (known.Contains(columns[i]) && !permitted.Contains(columns[i]))
                suspect.Add(i);
        }

        if (suspect.Count == 0)
            return 0;

        var blanked = 0;

        for (var r = 0; r < rows.Count; r++)
        {
            var values = rows[r].ToArray();

            foreach (var index in suspect)
            {
                if (values[index] is null)
                    continue;

                values[index] = null;
                blanked++;
            }

            rows[r] = values;
        }

        logger.LogError(
            "Result filter blanked {Count} values in columns [{Columns}] for use case {UseCase}. " +
            "Row level security should have kept these out; treat this as a defect.",
            blanked,
            string.Join(", ", suspect.Select(i => columns[i])),
            useCaseId);

        return blanked;
    }
}
