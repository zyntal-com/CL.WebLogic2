using System.Text.RegularExpressions;
using CL.WebLogic.Templates.Escaping;
using static CL.WebLogic.Templates.Parsing.TemplateMarkers;

namespace CL.WebLogic.Templates.Parsing;

// Mistakes that would otherwise be printed as text or quietly give nothing, and the messages about block tags.
// Only spellings that cannot be CSS, JavaScript or an unknown scope are refused: all other braces stay literal.
public sealed partial class TemplateParser
{
    private static readonly string[] SingleLineDirectives =
        ["{partial:", "{foreach:", "{if:", "{ifnot:", "{elseif:", "{switch:", "{widget:", "{form:"];

    private static readonly HashSet<string> UnknownClosers = new(StringComparer.OrdinalIgnoreCase)
    {
        "for", "fi", "end", "endif", "endfor", "endforeach", "endswitch", "endsection", "endblock", "each", "forech",
        "else", "empty", "widget", "form", "partial"
    };

    private static readonly HashSet<string> ForeignOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        "==", "===", "!=", "!==", "=", ">", "<", ">=", "<=", "&&", "||", "!", "equals", "neq"
    };

    // Something that was meant as a tag but stays text; named in the next missing or unexpected closer error.
    private (string Body, int Position)? _lookalike;

    // {else if x}, {elif}, {elseif x} (no colon): never valid CSS or JavaScript.
    [GeneratedRegex(@"^\s*(?:else[\s:_-]*if|el(?:s)?if)\b[\s:]*(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ElseIfSpelling();

    [GeneratedRegex(@"^\s*(?:(?:if|ifnot|foreach|switch|case)\s|\s+(?:if|ifnot|foreach|switch):|end\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenerOrEndSpelling();

    [GeneratedRegex(@"\{(?:(?:model|page|query|route|item|param|loop|user|theme|t|asset):[^{}\s]+|item(?:\|[^{}]*)?)\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScopedToken();

    /// <summary>Throws when <paramref name="body"/> (between braces, not a marker) is a misspelt tag.</summary>
    private void RejectMistake(string body, int start, TemplateStopKind stop, Action flush)
    {
        // {{…}} belongs to client-side template languages.
        if (start > 0 && _src[start - 1] == '{')
            return;

        var trimmed = body.Trim();
        var closer = trimmed.StartsWith('/') ? trimmed[1..].Trim() : null;
        var elseIf = ElseIfSpelling().Match(body);
        var spacedMarker = trimmed != body && IsMarker(trimmed) || closer is not null && IsMarker("/" + closer);
        var lateLeading = StartsWith(body, "layout:") || StartsWith(body, "extends:");

        if (closer is null && !elseIf.Success && !spacedMarker && !lateLeading)
        {
            if (OpenerOrEndSpelling().IsMatch(body))
                _lookalike = (body, start);
            return;
        }

        flush(); // the context at this tag
        var context = _html.Current;
        if (context == TemplateEncodingContext.Comment)
            return;
        var code = context is TemplateEncodingContext.Script or TemplateEncodingContext.Style;

        // "else if" cannot be script; {elif} and {elsif} could be an object shorthand.
        if (elseIf.Success && (!code || StartsWith(trimmed, "else")))
        {
            var rest = elseIf.Groups["rest"].Value.Trim();
            throw Error($"{{{body}}} is not a tag. Write {{elseif:{(rest.Length == 0 ? "condition" : rest)}}}.", start);
        }

        if (code)
            return;
        if (lateLeading && _html.InText)
            throw Error($"{{{body}}} only works as the first thing in a template ({{extends:}} and {{layout:}} come before any other text or comment). To print it, wrap it in {{verbatim}}.", start);
        if (closer is not null && UnknownClosers.Contains(closer))
            throw Error($"{{{body}}} is not a closing tag. The closers are {{/if}}, {{/ifnot}}, {{/foreach}}, {{/switch}}, {{/case}}, {{/section}} and {{/block}}.", start);
        if (!spacedMarker)
            return;

        var marker = closer is null ? trimmed : "/" + closer;
        // {empty} and {default} are words a script-like attribute may hold; only refuse them where they are a tag.
        if (Eq(marker, "empty") && (stop != TemplateStopKind.Foreach || !_html.InText))
            return;
        if ((Eq(marker, "default") || StartsWith(marker, "case:")) && (stop is not (TemplateStopKind.SwitchBody or TemplateStopKind.CaseBody) || !_html.InText))
            return;
        throw Error($"{{{body}}} is not a tag because of the spaces. Write {{{marker}}}.", start);
    }

    /// <summary>Throws for a block, partial, widget or form tag that has no '}' on its line.</summary>
    private void RejectUnfinishedDirective(Action flush)
    {
        foreach (var opener in SingleLineDirectives)
        {
            var after = _pos + opener.Length;
            if (after >= _src.Length || char.IsWhiteSpace(_src[after])
                || string.Compare(_src, _pos, opener, 0, opener.Length, StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            flush();
            // Only in element text: in an attribute, "{form:…" may start a client framework's object literal.
            if (_html.InText)
                throw Error($"{opener}…}} has no closing '}}' on the same line: a tag cannot span lines or be longer than {MaxDirectiveLength} characters.", _pos);
            return;
        }
    }

    /// <summary>Conditions written like code would be read as one long (missing) name and be quietly false.</summary>
    private void RejectConditionMistake(string condition, int start)
    {
        var words = SelectorSyntax.SplitWords(condition);
        var named = false; // inside a group: or permission: term, where everything up to and/or is a name
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            var previous = i > 0 ? words[i - 1].ToLowerInvariant() : "and";
            if (word.ToLowerInvariant() is "and" or "or")
            {
                named = false;
                continue;
            }
            if (previous is "and" or "or" or "not")
                named = NamesGroupOrPermission(word);
            if (word[0] is '"' or '\'')
                continue;
            var isValue = !named && previous is "eq" or "ne" or "gt" or "gte" or "lt" or "lte";
            // A value may be anything, an operator kept as data included.
            if (isValue && ForeignOperators.Contains(word))
                continue;
            var foreign = named ? word is "&&" or "||"
                : !isValue && (ForeignOperators.Contains(word) || word.IndexOfAny(['=', '<', '>']) >= 0 || word.Contains("&&", StringComparison.Ordinal));
            if (foreign)
                throw Error($"'{word}' is not an operator in {{if:{condition}}}. Use eq, ne, gt, gte, lt, lte, and, or, not.", start);
            if (named)
                continue;
            RejectFilter(word, $"the condition '{condition}'", start);
            if (isValue)
                continue;
            if (word.ToLowerInvariant() is not ("eq" or "ne" or "gt" or "gte" or "lt" or "lte"))
                continue;
            var last = i + 1;
            while (last < words.Count && words[last].ToLowerInvariant() is not ("and" or "or"))
                last++;
            if (i > 0 && last != i + 2)
                throw Error($"'{word}' needs one value after it in {{if:{condition}}}; quote a value with spaces ('…').", start);
        }
    }

    private static bool NamesGroupOrPermission(string word) =>
        StartsWith(word, "group:") || StartsWith(word, "accessgroup:") || StartsWith(word, "permission:");

    private void RejectFilter(string selector, string where, int start)
    {
        if (selector.Contains('|'))
            throw Error($"Filters only work where a value is written, not in {where}: the value would be missing. Filter in the template that writes it, or prepare it in the model.", start);
    }

    // A quoted partial argument is plain text, so a tag inside it would reach the page as typed.
    private void RejectQuotedToken(string name, string value, int start)
    {
        var token = ScopedToken().Match(value);
        if (token.Success)
            throw Error($"Partial argument '{name}' is in quotes, so {token.Value} is plain text. To pass the value write {name}={token.Value[1..^1]} without quotes and braces; {{t:…}} and {{asset:…}} belong in the partial itself.", start);
    }

    private string UnexpectedMarker(string body, TemplateStopKind stop, int openedAt)
    {
        if (stop == TemplateStopKind.Document)
            return $"Unexpected {{{body}}}: no block is open here.{LookalikeHint()}";

        var alternative = !Eq(body, "else") ? string.Empty
            : stop == TemplateStopKind.Foreach ? " A loop with no items is handled by {empty}."
            : stop is TemplateStopKind.CaseBody or TemplateStopKind.SwitchBody ? " A {switch} uses {default}."
            : string.Empty;
        return $"Unexpected {{{body}}}: expected {Closer(stop)} to close {TagAt(openedAt)} on line {LineOf(openedAt)}.{alternative}{LookalikeHint()}";
    }

    private string LookalikeHint() =>
        _lookalike is { } found
            ? $" Line {LineOf(found.Position)} has {{{found.Body}}}, which is not a tag (no spaces around ':'; closers are {{/name}})."
            : string.Empty;

    private string TagAt(int position)
    {
        var close = FindDirectiveEnd(position);
        return close < 0 ? "the block" : _src.Substring(position, close - position + 1);
    }

    private int LineOf(int position) => _src.AsSpan(0, Math.Clamp(position, 0, _src.Length)).Count('\n') + 1;
}
