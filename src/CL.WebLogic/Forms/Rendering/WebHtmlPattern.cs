using System.Globalization;
using System.Text;

namespace CL.WebLogic.Forms.Rendering;

/// <summary>
/// A .NET regular expression as the value of an HTML <c>pattern</c> attribute. Browsers compile that with the
/// <c>v</c> flag, which is stricter than .NET: an expression it refuses is not checked at all. Only the attribute
/// is converted; the server and the client script keep the expression as written.
/// <para>
/// .NET counts UTF-16 units and a browser code points, so outside the BMP (most emoji) a count differs. An expression
/// that asks for two or more of anything that takes such a character gets no attribute. The same written out
/// (<c>..</c>) is not detected.
/// </para>
/// </summary>
internal static class WebHtmlPattern
{
    // \d and \w are ASCII in a browser and Unicode in .NET: they are written out as the Unicode sets.
    private const string Digit = @"\p{Nd}";
    private const string Word = @"\p{L}\p{Mn}\p{Nd}\p{Pc}";
    private const string SyntaxCharacters = @"^$\.*+?()[]{}|/";
    private const string Doubled = "&!#$%*+,.:;<=>?@^`~";

    private static readonly HashSet<string> Categories = new(StringComparer.Ordinal)
    {
        "L", "Lu", "Ll", "Lt", "Lm", "Lo", "M", "Mn", "Mc", "Me", "N", "Nd", "Nl", "No", "P", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po",
        "S", "Sm", "Sc", "Sk", "So", "Z", "Zs", "Zl", "Zp", "C", "Cc", "Cf", "Cs", "Co", "Cn"
    };

    /// <summary>
    /// The expression for the attribute, or null when a browser cannot say the same (<c>\A</c>, <c>\b</c>,
    /// inline options, atomic and conditional groups, class subtraction, named blocks, …).
    /// </summary>
    public static string? Convert(string pattern)
    {
        var result = new StringBuilder(pattern.Length + 8);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<bool>(); // true for a lookaround, which takes no quantifier
        var (groups, highestReference, repeatable) = (0, 0, false);
        var wide = false; // the last atom takes a character outside the BMP: ".", a negation, \S, \W or \D
        var wideGroups = new Stack<bool>(); // per open group: whether something in it does
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            var from = i;
            var before = wide;
            wide = c == '.';
            switch (c)
            {
                case '\\':
                    if (++i >= pattern.Length) return null;
                    if (pattern[i] is >= '1' and <= '9')
                    {
                        // .NET counts named groups after the others, so numbers only mean the same without them.
                        if (i + 1 < pattern.Length && char.IsAsciiDigit(pattern[i + 1])) return null;
                        highestReference = Math.Max(highestReference, pattern[i] - '0');
                        result.Append('\\').Append(pattern[i]);
                    }
                    else if (Shorthand(pattern, ref i) is { } set)
                        result.Append(set.Negated ? "[^" + set.Body + "]" : set.Single ? set.Body : "[" + set.Body + "]");
                    else if (Character(pattern, ref i, inClass: false) is { } character)
                        result.Append(Literal(character));
                    else
                        return null;
                    wide = pattern[from + 1] is 'D' or 'W' or 'S' or 'P';
                    repeatable = true;
                    break;
                case '[':
                    if (!Class(pattern, ref i, result)) return null;
                    wide = IsWideClass(pattern.AsSpan(from, i - from + 1));
                    repeatable = true;
                    break;
                case '(':
                    if (Group(pattern, ref i, result, names, ref groups) is not { } lookaround) return null;
                    if (lookaround >= 0)
                    {
                        open.Push(lookaround == 1);
                        wideGroups.Push(false);
                    }
                    repeatable = false;
                    break;
                case ')':
                    if (open.Count == 0) return null;
                    repeatable = !open.Pop();
                    wide = wideGroups.Pop();
                    result.Append(c);
                    break;
                case '*' or '+' or '?':
                    // Lazy ("*?") follows a quantifier; anything else must follow something that can repeat.
                    if (!repeatable && !(c == '?' && i > 0 && pattern[i - 1] is '*' or '+' or '?' or '}')) return null;
                    result.Append(c);
                    repeatable = false;
                    break;
                case '{':
                    var end = QuantifierEnd(pattern, i);
                    if (end < 0)
                    {
                        result.Append(@"\{"); // .NET reads it as the character
                        repeatable = true;
                        break;
                    }
                    if (!repeatable || (before && AsksForTwo(pattern.AsSpan(i + 1, end - i - 1)))) return null;
                    result.Append(pattern, i, end - i + 1);
                    (i, repeatable) = (end, false);
                    break;
                case '}' or ']':
                    result.Append('\\').Append(c);
                    repeatable = true;
                    break;
                case '^' or '$' or '|':
                    result.Append(c);
                    repeatable = false;
                    break;
                default:
                    result.Append(c);
                    repeatable = true;
                    break;
            }
            if (wide && wideGroups.Count > 0)
            {
                wideGroups.Pop();
                wideGroups.Push(true);
            }
        }
        return open.Count == 0 && highestReference <= groups && (highestReference == 0 || names.Count == 0) ? result.ToString() : null;
    }

    private static bool IsWideClass(ReadOnlySpan<char> set) =>
        set.StartsWith("[^") || set.Contains(@"\S", StringComparison.Ordinal) || set.Contains(@"\W", StringComparison.Ordinal)
        || set.Contains(@"\D", StringComparison.Ordinal) || set.Contains(@"\P", StringComparison.Ordinal);

    // "{n}" or "{n,…}" with n of two or more.
    private static bool AsksForTwo(ReadOnlySpan<char> quantifier)
    {
        var comma = quantifier.IndexOf(',');
        var minimum = (comma < 0 ? quantifier : quantifier[..comma]).TrimStart('0');
        return minimum.Length > 1 || (minimum.Length == 1 && minimum[0] > '1');
    }

    /// <summary>Writes a group's opening. -1 for a comment, 1 for a lookaround, 0 for any other group; null: not convertible.</summary>
    private static int? Group(string pattern, ref int i, StringBuilder result, HashSet<string> names, ref int groups)
    {
        if (i + 1 >= pattern.Length || pattern[i + 1] != '?')
        {
            groups++;
            result.Append('(');
            return 0;
        }
        var rest = pattern.AsSpan(i + 2);
        if (rest.StartsWith("#"))
        {
            var close = pattern.IndexOf(')', i);
            if (close < 0) return null;
            i = close;
            return -1;
        }
        foreach (var (opening, lookaround) in (ReadOnlySpan<(string, int)>)[(":", 0), ("=", 1), ("!", 1), ("<=", 1), ("<!", 1)])
        {
            if (!rest.StartsWith(opening)) continue;
            result.Append("(?").Append(opening);
            i += 1 + opening.Length;
            return lookaround;
        }
        if (rest.Length == 0 || rest[0] is not ('<' or '\''))
            return null;
        var end = pattern.IndexOf(rest[0] == '<' ? '>' : '\'', i + 3);
        if (end < 0) return null;
        var name = pattern[(i + 3)..end];
        if (name.Length == 0 || char.IsAsciiDigit(name[0]) || !name.All(n => char.IsAsciiLetterOrDigit(n) || n == '_') || !names.Add(name))
            return null;
        result.Append("(?<").Append(name).Append('>');
        i = end;
        return 0;
    }

    /// <summary>Writes a character class; <paramref name="i"/> is on its "[" and ends on its "]".</summary>
    private static bool Class(string pattern, ref int i, StringBuilder result)
    {
        result.Append('[');
        i++;
        if (i < pattern.Length && pattern[i] == '^')
        {
            result.Append('^');
            i++;
        }
        var previous = '\0'; // the last character written as itself: two of some punctuators mean something in "v"
        var canStartRange = false;
        for (var first = true; i < pattern.Length; i++, first = false)
        {
            var c = pattern[i];
            if (c == ']' && !first)
            {
                result.Append(']');
                return true;
            }
            if (c == '[' && i + 1 < pattern.Length && pattern[i + 1] is ':' or '.' or '=')
                return false;
            if (c == '-' && i + 1 < pattern.Length && pattern[i + 1] == '[')
                return false; // class subtraction
            if (c == '-' && canStartRange && i + 1 < pattern.Length && pattern[i + 1] != ']')
            {
                i++;
                if (ClassCharacter(pattern, ref i) is not { } to) return false;
                result.Append('-').Append(InClass(to, ref previous));
                canStartRange = false;
                continue;
            }
            if (c == '\\' && i + 1 < pattern.Length)
            {
                var at = i + 1;
                if (Shorthand(pattern, ref at) is { } set)
                {
                    i = at;
                    result.Append(set.Negated ? "[^" + set.Body + "]" : set.Body);
                    (previous, canStartRange) = ('\0', false);
                    continue;
                }
            }
            if (ClassCharacter(pattern, ref i) is not { } character || char.IsSurrogate(character[^1]))
                return false;
            result.Append(InClass(character, ref previous));
            canStartRange = true;
        }
        return false;
    }

    /// <summary>The character at <paramref name="i"/> inside a class, plain or escaped.</summary>
    private static string? ClassCharacter(string pattern, ref int i)
    {
        if (pattern[i] != '\\')
            return pattern[i].ToString();
        return ++i < pattern.Length ? Character(pattern, ref i, inClass: true) : null;
    }

    private static string InClass(string character, ref char previous)
    {
        var c = character[0];
        if (character.Length > 1) // an escape such as \n, kept as it is
        {
            previous = '\0';
            return character;
        }
        var pair = c == previous && Doubled.Contains(c);
        previous = pair ? '\0' : c;
        if (c is '(' or ')' or '[' or ']' or '{' or '}' or '/' or '-' or '|' or '\\' or '^')
            return "\\" + c;
        if (!pair)
            return character;
        return SyntaxCharacters.Contains(c) ? "\\" + c : @"\x" + ((int)c).ToString("x2", CultureInfo.InvariantCulture);
    }

    private static string Literal(string character) =>
        character.Length == 1 && SyntaxCharacters.Contains(character[0]) ? "\\" + character : character;

    /// <summary><c>\d \w \s \p{…}</c> and their negations; <paramref name="i"/> is on the letter.</summary>
    private static (string Body, bool Negated, bool Single)? Shorthand(string pattern, ref int i)
    {
        switch (pattern[i])
        {
            case 'd': return (Digit, false, true);
            case 'D': return (@"\P{Nd}", false, true);
            case 'w': return (Word, false, false);
            case 'W': return (Word, true, false);
            case 's': return (@"\s", false, true);
            case 'S': return (@"\S", false, true);
            case 'p' or 'P':
                var end = i + 1 < pattern.Length && pattern[i + 1] == '{' ? pattern.IndexOf('}', i + 2) : -1;
                if (end < 0 || !Categories.Contains(pattern[(i + 2)..end])) return null;
                var set = "\\" + pattern[i..(end + 1)];
                i = end;
                return (set, false, true);
            default: return null;
        }
    }

    /// <summary>
    /// The character an escape stands for (<paramref name="i"/> is on what follows the backslash): as itself, or as
    /// an escape the browser reads the same way. Null for escapes it does not have.
    /// </summary>
    private static string? Character(string pattern, ref int i, bool inClass)
    {
        var c = pattern[i];
        switch (c)
        {
            case 't' or 'n' or 'r' or 'f' or 'v': return "\\" + c;
            case 'a': return @"\x07";
            case 'e': return @"\x1b";
            case 'b' when inClass: return @"\x08";
            case 'x' or 'u':
                var digits = c == 'x' ? 2 : 4;
                if (i + digits >= pattern.Length || !pattern.AsSpan(i + 1, digits).ToArray().All(char.IsAsciiHexDigit)) return null;
                var escape = string.Concat("\\", pattern.AsSpan(i, digits + 1));
                i += digits;
                return escape;
            default: return char.IsAsciiLetterOrDigit(c) || c == '_' ? null : c.ToString();
        }
    }

    /// <summary>The closing brace of <c>{n}</c>, <c>{n,}</c> or <c>{n,m}</c> starting at <paramref name="start"/>, else -1.</summary>
    private static int QuantifierEnd(string pattern, int start)
    {
        var i = start + 1;
        while (i < pattern.Length && char.IsAsciiDigit(pattern[i])) i++;
        if (i == start + 1) return -1;
        if (i < pattern.Length && pattern[i] == ',')
        {
            i++;
            while (i < pattern.Length && char.IsAsciiDigit(pattern[i])) i++;
        }
        return i < pattern.Length && pattern[i] == '}' ? i : -1;
    }
}
