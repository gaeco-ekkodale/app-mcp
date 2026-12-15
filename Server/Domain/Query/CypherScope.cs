// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;

namespace Gaeco.Mcp.Domain.Query;

/// <summary>
/// Restricts a traversal the model wrote to the nodes the caller may see.
/// </summary>
/// <remarks>
/// The graph store holds the union of every assigned use case and has no row level security. Every
/// <c>MATCH</c> is therefore given the condition that each node of its patterns has a classification
/// in <see cref="VisibleParameter"/>: a traversal can neither pass through nor filter on a node the
/// caller may not see, and an edge counts only between two visible nodes.
/// <para/>
/// That only holds if <c>MATCH</c> is the only way the statement reaches the graph, so everything
/// else that reads it is refused rather than rewritten: patterns outside <c>MATCH</c> (pattern
/// predicates, <c>EXISTS</c>, <c>COUNT {}</c>, pattern comprehensions), procedures, quantified
/// paths and shortest paths, and every function outside <see cref="Functions"/> (ArcadeDB's
/// <c>apoc.node.degree</c> counts invisible neighbours). The reader fails closed: whatever it does
/// not recognise is refused, including characters outside ASCII outside of literals, because
/// Cypher also reads a few Unicode dashes and angle brackets as arrows.
/// </remarks>
public static class CypherScope
{
    /// <summary>The parameter the visible classification identifiers are bound to.</summary>
    public const string VisibleParameter = "gaeco_visible";

    /// <summary>The prefix of the names the rewrite introduces; the model may not use it.</summary>
    private const string Reserved = "gaeco_";

    /// <summary>Statements and clauses that read the graph outside <c>MATCH</c>, or write.</summary>
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "CALL", "LOAD", "CREATE", "MERGE", "SET", "DELETE", "DETACH", "REMOVE", "FOREACH", "INSERT",
        "USE", "USING", "EXISTS", "SHORTESTPATH", "ALLSHORTESTPATHS", "SHORTEST", "FINISH"
    };

    /// <summary>The functions a traversal may call. None of them reads the graph.</summary>
    private static readonly HashSet<string> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        "count", "collect", "sum", "avg", "min", "max", "stdev", "stdevp", "percentilecont", "percentiledisc",
        "all", "any", "none", "single", "reduce",
        "size", "length", "nodes", "relationships", "head", "last", "tail", "range", "reverse", "isempty",
        "startnode", "endnode", "type", "labels", "keys", "properties", "id", "elementid", "coalesce",
        "tostring", "tointeger", "tofloat", "toboolean", "tolower", "toupper", "trim", "ltrim", "rtrim",
        "replace", "substring", "left", "right", "split", "abs", "ceil", "floor", "round", "sign",
        "randomuuid", "timestamp"
    };

    /// <summary>Words that may stand before a parenthesis without being a function call.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "MATCH", "WHERE", "AND", "OR", "XOR", "NOT", "IN", "RETURN", "WITH", "UNWIND", "DISTINCT",
        "WHEN", "THEN", "ELSE", "CASE", "CONTAINS", "IS", "AS", "BY", "SKIP", "LIMIT", "UNION", "ALL"
    };

    /// <summary>The clauses that end a <c>MATCH</c> and its <c>WHERE</c>.</summary>
    private static readonly HashSet<string> Clauses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MATCH", "OPTIONAL", "WITH", "RETURN", "UNWIND", "UNION", "ORDER", "SKIP", "LIMIT"
    };

    private const string Hint =
        " Write the traversal as MATCH patterns, for example " +
        "UNWIND $A AS x MATCH (a:Node {Id: x})-[:hasAddress]->(b:Node) RETURN DISTINCT b.Id; " +
        "use OPTIONAL MATCH instead of a pattern in WHERE.";

    /// <summary>
    /// Rewrites a traversal so that every path it matches consists of visible nodes only.
    /// </summary>
    /// <param name="cypher">The traversal as the model wrote it.</param>
    /// <param name="restricted">
    /// The traversal with every <c>MATCH</c> restricted; it reads <see cref="VisibleParameter"/>.
    /// </param>
    /// <param name="error">Why the traversal was refused, phrased for the model to act on.</param>
    /// <returns><c>true</c> when the traversal could be restricted.</returns>
    public static bool TryRestrict(string cypher, out string restricted, out string error)
    {
        restricted = string.Empty;

        if (!Tokenizer.TryRead(cypher, out var tokens, out error))
            return false;

        if (tokens.Count > 0 && tokens[^1].Is(";"))
            tokens.RemoveAt(tokens.Count - 1);

        if (tokens.Count == 0)
        {
            error = "The traversal is empty.";
            return false;
        }

        if (!TryMatchBrackets(tokens, out var partner, out var depth, out error)
            || !TryCheckTokens(tokens, out error))
            return false;

        var edits = new List<(int Position, int Length, string Text)>();
        var arrows = new HashSet<int>();
        var nodes = new HashSet<int>();
        var names = 0;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsKeyword(tokens, i, "MATCH"))
                continue;

            if (depth[i] != 0)
            {
                error = "MATCH is only accepted as a clause of its own, not inside an expression." + Hint;
                return false;
            }

            if (!TryRestrictMatch(tokens, partner, depth, i + 1, edits, arrows, nodes, ref names, out var next, out error))
                return false;

            i = next - 1;
        }

        if (!TryCheckPatterns(tokens, arrows, nodes, out error))
            return false;

        var end = tokens[^1].End;
        var text = new StringBuilder(cypher[..end]);

        foreach (var (position, length, insert) in edits.OrderByDescending(e => e.Position))
            text.Remove(position, length).Insert(position, insert);

        restricted = text.ToString();
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Adds the visibility condition for every node of one <c>MATCH</c> to its <c>WHERE</c>.
    /// </summary>
    /// <remarks>
    /// A pattern of fixed length gets a condition per node, anonymous nodes are named for it. A
    /// pattern with a relationship of variable length is named as a path and checked with
    /// <c>all(… IN nodes(path) …)</c>, because the nodes in between have no name. Per node is the
    /// cheaper of the two: ArcadeDB filters as it expands instead of after building each path.
    /// </remarks>
    private static bool TryRestrictMatch(
        List<Token> tokens,
        int[] partner,
        int[] depth,
        int start,
        List<(int Position, int Length, string Text)> edits,
        HashSet<int> arrows,
        HashSet<int> nodes,
        ref int names,
        out int next,
        out string error)
    {
        var conditions = new List<string>();
        var j = start;
        next = start;

        while (true)
        {
            var first = j;
            string? path = null;
            var openers = new List<int>();
            var fixedLength = true;

            if (j + 1 < tokens.Count && tokens[j].IsName && tokens[j + 1].Is("="))
            {
                path = tokens[j].Text;
                j += 2;
            }

            if (!At(tokens, j, "("))
            {
                error = "MATCH has to be followed by a pattern that starts with a node, like (a:Node)." + Hint;
                return false;
            }

            openers.Add(j);
            j = partner[j] + 1;

            while (j < tokens.Count && (tokens[j].Is("-") || tokens[j].Is("<")))
            {
                arrows.Add(j - 1);

                if (!TrySkipRelationship(tokens, partner, ref j, ref fixedLength) || !At(tokens, j, "("))
                {
                    error = "A relationship in a pattern has to be followed by a node, like -[:hasAddress]->(b:Node). " +
                            "Quantified paths are not accepted; write a variable length instead, like -[*1..3]->." + Hint;
                    return false;
                }

                openers.Add(j);
                j = partner[j] + 1;
            }

            nodes.UnionWith(openers);

            if (fixedLength)
            {
                foreach (var opener in openers)
                {
                    string variable;

                    if (tokens[opener + 1].IsName)
                    {
                        variable = tokens[opener + 1].Text;
                    }
                    else
                    {
                        variable = Reserved + "n" + ++names;
                        edits.Add((tokens[opener].End, 0, variable));
                    }

                    conditions.Add($"{variable}.ClassificationIdentifier IN ${VisibleParameter}");
                }
            }
            else
            {
                if (path is null)
                {
                    path = Reserved + "p" + ++names;
                    edits.Add((tokens[first].Start, 0, path + " = "));
                }

                conditions.Add(
                    $"all({Reserved}x IN nodes({path}) WHERE {Reserved}x.ClassificationIdentifier IN ${VisibleParameter})");
            }

            if (At(tokens, j, ","))
            {
                j++;
                continue;
            }

            break;
        }

        var condition = string.Join(" AND ", conditions.Distinct(StringComparer.Ordinal));

        if (IsKeyword(tokens, j, "WHERE"))
        {
            var end = j + 1;
            while (end < tokens.Count && !(depth[end] == 0 && IsClause(tokens, end)))
                end++;

            if (end == j + 1)
            {
                error = "WHERE has no condition.";
                return false;
            }

            edits.Add((tokens[j].Start, tokens[j].Length, $"WHERE {condition} AND ("));
            edits.Add((tokens[end - 1].End, 0, ")"));
            next = end;
        }
        else if (j == tokens.Count || IsClause(tokens, j))
        {
            edits.Add((tokens[j - 1].End, 0, $" WHERE {condition}"));
            next = j;
        }
        else
        {
            error = $"'{tokens[j].Text}' is not accepted after a MATCH pattern." + Hint;
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Skips one relationship: <c>-</c>, <c>&lt;-</c>, an optional <c>[…]</c>, <c>-</c>, <c>-&gt;</c>.</summary>
    /// <param name="tokens">The statement.</param>
    /// <param name="partner">The partner of every bracket.</param>
    /// <param name="j">The first token of the relationship; afterwards the first token after it.</param>
    /// <param name="fixedLength">
    /// Cleared unless the brackets hold nothing but a name, types and a property map: anything else
    /// (<c>*</c>, a range, a condition) may stand for more than one hop.
    /// </param>
    private static bool TrySkipRelationship(List<Token> tokens, int[] partner, ref int j, ref bool fixedLength)
    {
        if (At(tokens, j, "<"))
            j++;

        if (!At(tokens, j, "-"))
            return false;

        j++;

        if (At(tokens, j, "["))
        {
            if (!IsSingleHop(tokens, partner, j))
                fixedLength = false;

            j = partner[j] + 1;
        }

        if (!At(tokens, j, "-"))
            return false;

        j++;

        if (At(tokens, j, ">"))
            j++;

        return true;
    }

    /// <summary>Whether <c>[…]</c> holds only <c>r</c>, <c>:T|U</c> and <c>{…}</c>, in that order.</summary>
    private static bool IsSingleHop(List<Token> tokens, int[] partner, int open)
    {
        var close = partner[open];
        var k = open + 1;

        if (k < close && tokens[k].IsName)
            k++;

        if (k < close && tokens[k].Is(":"))
        {
            k++;
            if (k >= close || !tokens[k].IsName)
                return false;

            k++;

            while (k < close && tokens[k].Is("|"))
            {
                k++;
                if (k < close && tokens[k].Is(":"))
                    k++;

                if (k >= close || !tokens[k].IsName)
                    return false;

                k++;
            }
        }

        if (k < close && tokens[k].Is("{"))
            k = partner[k] + 1;

        return k == close;
    }

    /// <summary>
    /// Refuses every pattern outside <c>MATCH</c>: a node followed by <c>-[</c>, <c>--</c>,
    /// <c>-&gt;</c> or <c>&lt;-</c>, or an anonymous node <c>(:Label)</c>.
    /// </summary>
    private static bool TryCheckPatterns(
        List<Token> tokens, HashSet<int> arrows, HashSet<int> nodes, out string error)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Is("(") && tokens[i + 1].Is(":") && !nodes.Contains(i))
            {
                error = "Patterns are only accepted in MATCH, not in WHERE, RETURN or other expressions." + Hint;
                return false;
            }

            if (i + 2 >= tokens.Count || !tokens[i].Is(")") || arrows.Contains(i))
                continue;

            var a = tokens[i + 1];
            var b = tokens[i + 2];

            if ((a.Is("-") && (b.Is("[") || b.Is("-") || b.Is(">"))) || (a.Is("<") && b.Is("-")))
            {
                error = "Patterns are only accepted in MATCH, not in WHERE, RETURN or other expressions." + Hint;
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    /// <summary>The checks that do not depend on where a token stands in a pattern.</summary>
    private static bool TryCheckTokens(List<Token> tokens, out string error)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var previous = i > 0 ? tokens[i - 1] : default;
            var following = i + 1 < tokens.Count ? tokens[i + 1] : default;

            if (token.Is(";"))
            {
                error = "Send one statement at a time; this one contains more than one.";
                return false;
            }

            if (token.IsName && token.Text.Trim('`').StartsWith(Reserved, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Names starting with {Reserved} are reserved.";
                return false;
            }

            if (token.Kind == TokenKind.Word && IsKeyword(tokens, i, token.Text))
            {
                if (Refused.Contains(token.Text))
                {
                    error = $"{token.Text.ToUpperInvariant()} is not accepted: query_graph reads the graph through MATCH only." + Hint;
                    return false;
                }

                if (token.IsWord("OPTIONAL") && !following.IsWord("MATCH"))
                {
                    error = "OPTIONAL is only accepted as OPTIONAL MATCH.";
                    return false;
                }
            }

            // A function call. Namespaced and quoted names are refused outright.
            if (token.IsName && following.Is("(")
                && (previous.Is(".") || token.Kind == TokenKind.QuotedName
                    || !(Keywords.Contains(token.Text) || Functions.Contains(token.Text))))
            {
                var called = previous.Is(".") && i >= 2 ? $"{tokens[i - 2].Text}.{token.Text}" : token.Text;
                error = $"The function {called} is not available in query_graph. Available: " +
                        string.Join(", ", Functions.Order(StringComparer.Ordinal)) + ".";
                return false;
            }

            // A map or map projection, never a subquery: COUNT { … }, EXISTS { … }, CALL { … }.
            if (token.Is("{"))
            {
                var inner = following;
                var afterInner = i + 2 < tokens.Count ? tokens[i + 2] : default;

                var isMap = inner.Is("}") || inner.Is(".")
                    || (inner.IsName && (afterInner.Is(":") || afterInner.Is(",") || afterInner.Is("}")));

                if (!isMap)
                {
                    error = "Braces are only accepted around a map, like {Id: x}; subqueries are not." + Hint;
                    return false;
                }
            }

            // A pattern comprehension: [(a)-->(b) | b.Id].
            if (token.Is("[") && following.Is("("))
            {
                error = "Pattern comprehensions are not accepted." + Hint;
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Whether a word is used as a keyword here rather than as a property, a label or relationship
    /// type, or a map key.
    /// </summary>
    private static bool IsKeyword(List<Token> tokens, int index, string word)
    {
        if (index >= tokens.Count || !tokens[index].IsWord(word))
            return false;

        var previous = index > 0 ? tokens[index - 1] : default;
        var following = index + 1 < tokens.Count ? tokens[index + 1] : default;

        return !(previous.Is(".") || previous.Is(":") || following.Is(":"));
    }

    /// <summary>Whether a token starts the next clause. <c>STARTS WITH</c> and <c>ENDS WITH</c> do not.</summary>
    private static bool IsClause(List<Token> tokens, int index)
    {
        var token = tokens[index];
        if (token.Kind != TokenKind.Word || !Clauses.Contains(token.Text) || !IsKeyword(tokens, index, token.Text))
            return false;

        return !(token.IsWord("WITH") && index > 0
                 && (tokens[index - 1].IsWord("STARTS") || tokens[index - 1].IsWord("ENDS")));
    }

    /// <summary>Pairs every bracket with its partner and records the nesting depth of each token.</summary>
    private static bool TryMatchBrackets(List<Token> tokens, out int[] partner, out int[] depth, out string error)
    {
        partner = new int[tokens.Count];
        depth = new int[tokens.Count];
        var open = new Stack<int>();

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            depth[i] = open.Count;
            partner[i] = -1;

            if (token.Is("(") || token.Is("[") || token.Is("{"))
            {
                open.Push(i);
                continue;
            }

            if (!(token.Is(")") || token.Is("]") || token.Is("}")))
                continue;

            var expected = token.Is(")") ? "(" : token.Is("]") ? "[" : "{";

            if (open.Count == 0 || !tokens[open.Peek()].Is(expected))
            {
                error = $"Unbalanced '{token.Text}'.";
                return false;
            }

            var opener = open.Pop();
            partner[opener] = i;
            partner[i] = opener;
            depth[i] = open.Count;
        }

        if (open.Count > 0)
        {
            error = $"Unclosed '{tokens[open.Peek()].Text}'.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool At(List<Token> tokens, int index, string text) =>
        index < tokens.Count && tokens[index].Is(text);

    private enum TokenKind
    {
        Word,
        QuotedName,
        Literal,
        Parameter,
        Symbol
    }

    private readonly record struct Token(TokenKind Kind, int Start, string Text)
    {
        public int Length => Text.Length;

        public int End => Start + Text.Length;

        public bool IsName => Kind is TokenKind.Word or TokenKind.QuotedName;

        public bool Is(string symbol) => Kind == TokenKind.Symbol && Text == symbol;

        public bool IsWord(string word) =>
            Kind == TokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);

    }

    /// <summary>Splits a statement into tokens; comments and whitespace are dropped.</summary>
    private static class Tokenizer
    {
        public static bool TryRead(string text, out List<Token> tokens, out string error)
        {
            tokens = [];
            var i = 0;

            while (i < text.Length)
            {
                var c = text[i];

                if (c is ' ' or '\t' or '\r' or '\n')
                {
                    i++;
                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    var stop = text.IndexOfAny(['\r', '\n'], i);
                    var end = stop < 0 ? text.Length : stop;

                    if (!IsPlain(text, i, end, out error))
                        return false;

                    i = end;
                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        error = "Unclosed comment.";
                        return false;
                    }

                    if (!IsPlain(text, i, close, out error))
                        return false;

                    i = close + 2;
                    continue;
                }

                var start = i;

                if (c is '\'' or '"')
                {
                    i++;
                    while (i < text.Length && text[i] != c)
                        i += text[i] == '\\' ? 2 : 1;

                    if (i >= text.Length)
                    {
                        error = "Unclosed string.";
                        return false;
                    }

                    i++;
                    tokens.Add(new Token(TokenKind.Literal, start, text[start..i]));
                    continue;
                }

                if (c == '`')
                {
                    if (!TrySkipBackticks(text, ref i))
                    {
                        error = "Unclosed `name`.";
                        return false;
                    }

                    tokens.Add(new Token(TokenKind.QuotedName, start, text[start..i]));
                    continue;
                }

                if (c == '$')
                {
                    i++;
                    if (i < text.Length && text[i] == '`')
                    {
                        if (!TrySkipBackticks(text, ref i))
                        {
                            error = "Unclosed `name`.";
                            return false;
                        }
                    }
                    else
                    {
                        while (i < text.Length && IsWordChar(text[i]))
                            i++;
                    }

                    tokens.Add(new Token(TokenKind.Parameter, start, text[start..i]));
                    continue;
                }

                if (IsWordChar(c))
                {
                    while (i < text.Length && IsWordChar(text[i]))
                        i++;

                    var kind = char.IsAsciiDigit(c) ? TokenKind.Literal : TokenKind.Word;
                    tokens.Add(new Token(kind, start, text[start..i]));
                    continue;
                }

                if (!IsPlain(text, i, i + 1, out error))
                    return false;

                i++;
                tokens.Add(new Token(TokenKind.Symbol, start, text[start..i]));
            }

            error = string.Empty;
            return true;
        }

        private static bool TrySkipBackticks(string text, ref int i)
        {
            i++;
            while (i < text.Length)
            {
                if (text[i] != '`')
                {
                    i++;
                    continue;
                }

                if (i + 1 < text.Length && text[i + 1] == '`')
                {
                    i += 2;
                    continue;
                }

                i++;
                return true;
            }

            return false;
        }

        private static bool IsWordChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

        /// <summary>
        /// Refuses characters outside printable ASCII, tab and line breaks. Cypher reads some Unicode
        /// dashes and angle brackets as arrows and some Unicode spaces as line ends.
        /// </summary>
        private static bool IsPlain(string text, int start, int end, out string error)
        {
            for (var i = start; i < end; i++)
            {
                var c = text[i];
                if (c > 127 || (char.IsControl(c) && c is not ('\t' or '\r' or '\n')))
                {
                    error = $"The character '{c}' is only accepted inside a string. Write names and arrows in ASCII.";
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }
    }
}
