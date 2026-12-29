using CL.WebLogic.Templates.Ast;

namespace CL.WebLogic.Templates.Parsing;

/// <summary>
/// The small expression grammars inside tokens and conditions: selectors (<c>scope:path</c>),
/// filter chains (<c>|name:arg</c>) and <c>{if:…}</c> conditions.
/// </summary>
internal static class SelectorSyntax
{
    /// <summary>Maps a scope word to a scope, or null when it is not a known scope.</summary>
    public static TemplateScope? MapScope(string scopeWord) => scopeWord.Trim().ToLowerInvariant() switch
    {
        "model" => TemplateScope.Model,
        "page" => TemplateScope.Page,
        "query" => TemplateScope.Query,
        "route" => TemplateScope.Route,
        "item" => TemplateScope.Item,
        "param" => TemplateScope.Param,
        "loop" => TemplateScope.Loop,
        "user" => TemplateScope.User,
        "theme" => TemplateScope.Theme,
        _ => null
    };

    /// <summary>
    /// Parses <c>scope:path</c> or a bare <c>path</c>. A bare name that is an active loop alias is that loop's
    /// item. A scope word that names an active loop
    /// alias becomes an alias selector; any other unknown scope word returns null.
    /// </summary>
    public static TemplateSelector? TryParseSelector(string raw, Func<string, bool> isAlias)
    {
        var selector = (raw ?? string.Empty).Trim();
        var separator = selector.IndexOf(':');
        if (separator < 0)
        {
            return isAlias(selector)
                ? new TemplateSelector(TemplateScope.Alias, string.Empty, selector)
                : new TemplateSelector(TemplateScope.None, selector);
        }

        var word = selector.Substring(0, separator).Trim();
        var key = selector.Substring(separator + 1).Trim();

        if (MapScope(word) is { } scope)
            return new TemplateSelector(scope, key);

        return isAlias(word) ? new TemplateSelector(TemplateScope.Alias, key, word) : null;
    }

    /// <summary>Splits <c>selector|filter:arg|filter</c>; pipes inside quotes are ignored.</summary>
    public static (string Selector, IReadOnlyList<TemplateFilter> Filters) ParseExpression(string expression)
    {
        var pipe = expression.IndexOf('|');
        if (pipe < 0)
            return (expression.Trim(), []);

        var filters = new List<TemplateFilter>();
        foreach (var raw in SplitFilterChain(expression.Substring(pipe + 1)))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
                continue;

            var colon = trimmed.IndexOf(':');
            filters.Add(colon < 0
                ? new TemplateFilter(trimmed, null)
                : new TemplateFilter(trimmed.Substring(0, colon).Trim(), Unquote(trimmed.Substring(colon + 1).Trim())));
        }

        return (expression.Substring(0, pipe).Trim(), filters);
    }

    /// <summary>
    /// Parses a condition: terms joined by <c>or</c> and <c>and</c> (<c>and</c> binds tighter), each optionally
    /// preceded by <c>not</c>. A term is <c>auth</c>, <c>group:a,b</c> (or <c>accessgroup:a,b</c>), <c>permission:x</c>,
    /// a comparison (<c>lhs op rhs</c>) or plain selector truthiness. Returns null when any term has an unknown scope
    /// or is empty (<c>a and</c>).
    /// </summary>
    public static TemplateCondition? TryParseCondition(string expression, Func<string, bool> isAlias)
    {
        var expr = (expression ?? string.Empty).Trim();
        var words = Words(expr);
        if (!words.Any(w => IsWord(expr, w, "and") || IsWord(expr, w, "or") || IsWord(expr, w, "not")))
            return TryParseTerm(expr, isAlias);

        var alternatives = new List<TemplateCondition>();
        foreach (var orPart in Split(words, w => IsWord(expr, w, "or")))
        {
            var all = new List<TemplateCondition>();
            foreach (var andPart in Split(orPart, w => IsWord(expr, w, "and")))
            {
                var negations = 0;
                while (andPart.Count > negations && IsWord(expr, andPart[negations], "not"))
                    negations++;
                if (negations == andPart.Count)
                    return null;
                var first = andPart[negations];
                var last = andPart[^1];
                if (TryParseTerm(expr.Substring(first.Start, last.Start + last.Length - first.Start), isAlias) is not { } term)
                    return null;
                for (var n = 0; n < negations; n++)
                    term = new NotCondition(term);
                all.Add(term);
            }
            alternatives.Add(all.Count == 1 ? all[0] : new AndCondition(all));
        }
        return alternatives.Count == 1 ? alternatives[0] : new OrCondition(alternatives);
    }

    /// <summary>The whitespace-separated words of a condition, quoted literals kept whole.</summary>
    public static List<string> SplitWords(string expression) =>
        Words(expression).ConvertAll(w => expression.Substring(w.Start, w.Length));

    // Whitespace-separated words of a condition, keeping quoted literals ('a b') whole.
    private static List<(int Start, int Length)> Words(string expr)
    {
        var words = new List<(int, int)>();
        var i = 0;
        while (i < expr.Length)
        {
            while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
            if (i >= expr.Length) break;
            var start = i;
            var quote = '\0';
            while (i < expr.Length && (quote != '\0' || !char.IsWhiteSpace(expr[i])))
            {
                if (quote == '\0' && expr[i] is '"' or '\'')
                    quote = expr[i];
                else if (expr[i] == quote)
                    quote = '\0';
                i++;
            }
            words.Add((start, i - start));
        }
        return words;
    }

    private static bool IsWord(string expr, (int Start, int Length) word, string keyword) =>
        word.Length == keyword.Length && string.Compare(expr, word.Start, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static List<List<(int Start, int Length)>> Split(List<(int Start, int Length)> words, Func<(int Start, int Length), bool> separator)
    {
        var parts = new List<List<(int, int)>> { new() };
        foreach (var word in words)
        {
            if (separator(word))
                parts.Add([]);
            else
                parts[^1].Add(word);
        }
        return parts;
    }

    private static TemplateCondition? TryParseTerm(string expr, Func<string, bool> isAlias)
    {
        if (expr.Length == 0)
            return null;

        if (string.Equals(expr, "auth", StringComparison.OrdinalIgnoreCase))
            return new AuthCondition();

        if (expr.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
            return new GroupCondition(SplitValues(expr.Substring("group:".Length)));

        // v1 spelling, kept so existing themes parse unchanged.
        if (expr.StartsWith("accessgroup:", StringComparison.OrdinalIgnoreCase))
            return new GroupCondition(SplitValues(expr.Substring("accessgroup:".Length)));

        if (expr.StartsWith("permission:", StringComparison.OrdinalIgnoreCase))
            return new PermissionCondition(expr.Substring("permission:".Length).Trim());

        var parts = Words(expr).Select(w => expr.Substring(w.Start, w.Length)).ToArray(); // quoted values may contain spaces
        if (parts.Length == 3 && TryParseOp(parts[1], out var op))
        {
            var left = TryParseSelector(parts[0], isAlias);
            return left is null ? null : new CompareCondition(left, op, ParseOperand(parts[2], isAlias));
        }

        var selector = TryParseSelector(expr, isAlias);
        return selector is null ? null : new TruthyCondition(selector);
    }

    /// <summary>Splits a comma / semicolon list.</summary>
    public static IReadOnlyList<string> SplitValues(string value) =>
        value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static TemplateOperand ParseOperand(string raw, Func<string, bool> isAlias)
    {
        var token = raw.Trim();
        if (token.Length >= 2 && (token[0] == '"' || token[0] == '\'') && token[^1] == token[0])
            return TemplateOperand.FromLiteral(token.Substring(1, token.Length - 2));

        var separator = token.IndexOf(':');
        if (separator > 0)
        {
            var word = token.Substring(0, separator);
            if ((MapScope(word) is not null || isAlias(word)) && TryParseSelector(token, isAlias) is { } selector)
                return TemplateOperand.FromSelector(selector);
        }

        return TemplateOperand.FromLiteral(token);
    }

    private static bool TryParseOp(string word, out CompareOp op)
    {
        switch (word.Trim().ToLowerInvariant())
        {
            case "eq": op = CompareOp.Eq; return true;
            case "ne": op = CompareOp.Ne; return true;
            case "gt": op = CompareOp.Gt; return true;
            case "gte": op = CompareOp.Gte; return true;
            case "lt": op = CompareOp.Lt; return true;
            case "lte": op = CompareOp.Lte; return true;
            default: op = CompareOp.Eq; return false;
        }
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0]
            ? value.Substring(1, value.Length - 2)
            : value;

    private static IEnumerable<string> SplitFilterChain(string input)
    {
        var quote = '\0';
        var start = 0;
        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (quote == '\0' && (c == '"' || c == '\''))
                quote = c;
            else if (c == quote)
                quote = '\0';
            else if (c == '|' && quote == '\0')
            {
                yield return input.Substring(start, i - start);
                start = i + 1;
            }
        }

        if (start < input.Length)
            yield return input.Substring(start);
    }
}
