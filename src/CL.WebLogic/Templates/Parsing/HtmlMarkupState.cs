using CL.WebLogic.Templates.Escaping;

namespace CL.WebLogic.Templates.Parsing;

/// <summary>
/// One position of the HTML tokenizer that <see cref="HtmlContextTracker"/> follows: element text, a tag,
/// an attribute (and which one), a raw-text or escapable raw-text element, or a comment. It models the
/// parts of the HTML tokenizer that decide where a template value lands, and is cloneable so the parser
/// can follow the branches of <c>{if}</c> / <c>{switch}</c> separately.
/// </summary>
internal sealed class HtmlMarkupState
{
    private static readonly HashSet<string> UrlAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href", "src", "action", "formaction", "poster", "cite", "data", "background", "srcset", "imagesrcset",
        "xlink:href", "manifest", "longdesc", "icon", "ping", "codebase", "archive"
    };

    // Elements whose text the browser does not parse as markup: script and style (raw text, with their own
    // value rules), textarea and title (escapable raw text) and the legacy raw-text elements.
    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "textarea", "title", "xmp", "iframe", "noembed", "noframes", "noscript"
    };

    // SVG animation values set another attribute (for example an <a>'s href) to the given value.
    private static readonly HashSet<string> SvgAnimationElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "set", "animate", "animatemotion", "animatetransform", "animatecolor"
    };

    private static readonly HashSet<string> SvgAnimationAttributes = new(StringComparer.OrdinalIgnoreCase) { "to", "from", "values", "by" };

    private State _state = State.Text;
    private string _tagName = string.Empty;
    private bool _closingTag;
    private string _attrName = string.Empty;
    private char _quote;
    private string _rawTextElement = string.Empty;
    private string _pending = string.Empty;
    private char _jsQuote;
    private bool _jsEscape;
    private char _jsComment;
    private char _jsPrevious;
    private bool _sawName;      // the current tag has name / property / itemprop / charset (meta content is plain text)
    private bool _sawHttpEquiv; // the current tag has http-equiv (meta content may be a refresh URL)
    private int _foreignDepth;  // open <svg> / <math>: their <title> is an ordinary element

    private enum State { Text, Tag, TagName, AttrName, AfterAttrName, BeforeAttrValue, AttrValueQuoted, AttrValueUnquoted, Comment, BogusComment, RawText }

    /// <summary>The encoding context for a value written at this position.</summary>
    public TemplateEncodingContext Current => _state switch
    {
        // "<!--{value}": the value is the start of a comment.
        State.Text when _pending.StartsWith("<!--", StringComparison.Ordinal) => TemplateEncodingContext.Comment,
        // "<{value}", "</{value}" or "<!{value}" would let the value name the tag: treat it like a tag body (refused).
        State.Text when _pending.Length > 0 => TemplateEncodingContext.TagBody,
        State.Text => TemplateEncodingContext.Html,
        State.Comment or State.BogusComment => TemplateEncodingContext.Comment,
        State.RawText when Is(_rawTextElement, "script") => TemplateEncodingContext.Script,
        State.RawText when Is(_rawTextElement, "style") => TemplateEncodingContext.Style,
        // textarea, title, xmp, ...: the value can never close the element because '<' is encoded.
        State.RawText => TemplateEncodingContext.Html,
        State.AttrValueQuoted => ForAttribute(),
        State.AttrValueUnquoted or State.BeforeAttrValue => TemplateEncodingContext.UnquotedAttribute,
        _ => TemplateEncodingContext.TagBody
    };

    /// <summary>True inside a '…' or "…" string literal of a script element.</summary>
    public bool InScriptString => _state == State.RawText && _jsQuote is '"' or '\'';

    /// <summary>True inside a `…` template literal of a script element.</summary>
    public bool InScriptTemplateLiteral => _state == State.RawText && _jsQuote == '`';

    /// <summary>True in element text (not in a tag, comment or raw-text element, nothing pending).</summary>
    public bool InText => _state == State.Text && _pending.Length == 0;

    /// <summary>A copy that can be fed independently.</summary>
    public HtmlMarkupState Clone() => (HtmlMarkupState)MemberwiseClone();

    /// <summary>
    /// True when both positions behave the same for everything that follows: the fields that no longer
    /// matter in the current state (the name of an attribute already closed, say) are ignored.
    /// </summary>
    public bool SameAs(HtmlMarkupState other)
    {
        if (_state != other._state || _pending != other._pending || _foreignDepth != other._foreignDepth)
            return false;

        return _state switch
        {
            State.Text or State.Comment or State.BogusComment => true,
            State.RawText => Is(_rawTextElement, other._rawTextElement)
                && _jsQuote == other._jsQuote && _jsEscape == other._jsEscape && _jsComment == other._jsComment
                && SignificantPrevious(_jsPrevious) == SignificantPrevious(other._jsPrevious),
            State.TagName => SameTag(other),
            State.Tag => SameTag(other),
            State.AttrValueQuoted => SameTag(other) && Is(_attrName, other._attrName) && _quote == other._quote,
            _ => SameTag(other) && Is(_attrName, other._attrName)
        };
    }

    /// <summary>Advances the state machine over literal template text.</summary>
    public void Feed(string text)
    {
        // A few lookaheads ("<!--", "-->", "</script") may straddle chunks; carry the tail over.
        var input = _pending + text;
        _pending = string.Empty;

        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            switch (_state)
            {
                case State.Text:
                    if (c == '<' && !FeedTagOpen(input, ref i))
                        return;
                    break;

                case State.Comment:
                    if (StartsWith(input, i, "-->")) { _state = State.Text; i += 2; }
                    else if (StartsWith(input, i, "--!>")) { _state = State.Text; i += 3; }
                    else if (c == '-' && IsCommentEndPrefix(input.Substring(i))) { _pending = input.Substring(i); return; }
                    break;

                case State.BogusComment:
                    if (c == '>') _state = State.Text;
                    break;

                case State.RawText:
                    // Only "</script" followed by whitespace, '/' or '>' ends the element ("</scripture" does not).
                    var close = "</" + _rawTextElement;
                    var after = i + close.Length;
                    if (StartsWith(input, i, close) && after < input.Length && (char.IsWhiteSpace(input[after]) || input[after] is '/' or '>'))
                    {
                        StartTag(closing: true);
                        i += 1;
                    }
                    else if (input.Length - i <= close.Length && close.StartsWith(input.Substring(i), StringComparison.OrdinalIgnoreCase))
                    {
                        _pending = input.Substring(i);
                        return;
                    }
                    else if (Is(_rawTextElement, "script"))
                    {
                        TrackScriptString(c);
                    }
                    break;

                case State.TagName:
                    if (char.IsLetterOrDigit(c) || c is '-' or ':') _tagName += c;
                    else if (c == '>') EndTag();
                    else _state = State.Tag;
                    break;

                case State.Tag:
                    if (c == '>') EndTag();
                    else if (!char.IsWhiteSpace(c) && c != '/') { _state = State.AttrName; _attrName = c.ToString(); }
                    break;

                case State.AttrName:
                    if (c == '=') { NoteAttribute(); _state = State.BeforeAttrValue; }
                    else if (c == '>') { NoteAttribute(); EndTag(); }
                    else if (char.IsWhiteSpace(c)) { NoteAttribute(); _state = State.AfterAttrName; }
                    else _attrName += c;
                    break;

                case State.AfterAttrName:
                    if (c == '=') _state = State.BeforeAttrValue;
                    else if (c == '>') EndTag();
                    else if (!char.IsWhiteSpace(c) && c != '/') { _state = State.AttrName; _attrName = c.ToString(); }
                    break;

                case State.BeforeAttrValue:
                    if (c is '"' or '\'') { _quote = c; _state = State.AttrValueQuoted; }
                    else if (c == '>') EndTag();
                    else if (!char.IsWhiteSpace(c)) _state = State.AttrValueUnquoted;
                    break;

                case State.AttrValueQuoted:
                    if (c == _quote) _state = State.Tag;
                    break;

                case State.AttrValueUnquoted:
                    if (char.IsWhiteSpace(c)) _state = State.Tag;
                    else if (c == '>') EndTag();
                    break;
            }
        }
    }

    /// <summary>Handles a '&lt;' in element text. Returns false when the rest was kept as pending lookahead.</summary>
    private bool FeedTagOpen(string input, ref int i)
    {
        var rest = input.Length - i;
        if (rest < 2) { _pending = input.Substring(i); return false; }

        var next = input[i + 1];
        if (next == '!')
        {
            if (rest < 4 && "<!--".StartsWith(input.Substring(i), StringComparison.Ordinal)) { _pending = input.Substring(i); return false; }
            if (!StartsWith(input, i, "<!--")) { _state = State.BogusComment; i += 1; return true; }

            // "<!-->" and "<!--->" are complete (empty) comments.
            if (rest == 4 || (rest == 5 && input[i + 4] == '-')) { _pending = input.Substring(i); return false; }
            if (input[i + 4] == '>') { i += 4; return true; }
            if (input[i + 4] == '-' && input[i + 5] == '>') { i += 5; return true; }
            _state = State.Comment;
            i += 3;
            return true;
        }

        if (next == '?') { _state = State.BogusComment; i += 1; return true; }
        if (char.IsAsciiLetter(next)) { StartTag(closing: false); return true; }
        if (next != '/') return true;

        if (rest < 3) { _pending = input.Substring(i); return false; }
        var third = input[i + 2];
        if (char.IsAsciiLetter(third)) { StartTag(closing: true); i += 1; }
        else if (third == '>') i += 2; // "</>" is ignored
        else { _state = State.BogusComment; i += 1; }
        return true;
    }

    private void StartTag(bool closing)
    {
        _state = State.TagName;
        _tagName = string.Empty;
        _closingTag = closing;
        _sawName = false;
        _sawHttpEquiv = false;
    }

    private void NoteAttribute()
    {
        if (Is(_attrName, "http-equiv")) _sawHttpEquiv = true;
        else if (Is(_attrName, "name") || Is(_attrName, "property") || Is(_attrName, "itemprop") || Is(_attrName, "charset")) _sawName = true;
    }

    private void TrackScriptString(char c)
    {
        // A quote inside a comment ("// don't") must not open a string.
        if (_jsComment != '\0')
        {
            var ends = _jsComment == '/' ? c is '\n' or '\r' : _jsPrevious == '*' && c == '/';
            if (ends) _jsComment = '\0';
            _jsPrevious = ends ? '\0' : c;
            return;
        }
        if (_jsQuote == '\0')
        {
            if (_jsPrevious == '/' && c is '/' or '*')
            {
                _jsComment = c;
                _jsPrevious = '\0';
                return;
            }
            if (c is '"' or '\'' or '`') _jsQuote = c;
            _jsPrevious = c;
            return;
        }
        if (_jsEscape) _jsEscape = false;
        else if (c == '\\') _jsEscape = true;
        else if (c == _jsQuote) _jsQuote = '\0';
    }

    private void EndTag()
    {
        _jsQuote = '\0';
        _jsEscape = false;
        _jsComment = '\0';
        _jsPrevious = '\0';
        var foreign = Is(_tagName, "svg") || Is(_tagName, "math");
        if (foreign)
            _foreignDepth = _closingTag ? Math.Max(0, _foreignDepth - 1) : _foreignDepth + 1;

        if (!_closingTag && RawTextElements.Contains(_tagName) && !(_foreignDepth > 0 && Is(_tagName, "title")))
        {
            _state = State.RawText;
            _rawTextElement = _tagName.ToLowerInvariant();
            return;
        }

        _state = State.Text;
    }

    private TemplateEncodingContext ForAttribute()
    {
        var name = _attrName;
        // srcdoc is an HTML document the browser entity-decodes and runs: as dangerous as a handler.
        if ((name.StartsWith("on", StringComparison.OrdinalIgnoreCase) && name.Length > 2) || Is(name, "srcdoc"))
            return TemplateEncodingContext.EventHandler;
        if (Is(name, "style"))
            return TemplateEncodingContext.StyleAttribute;
        if (Is(_tagName, "img") && Is(name, "src"))
            return TemplateEncodingContext.ImageUrlAttribute;
        if (UrlAttributes.Contains(name))
            return TemplateEncodingContext.UrlAttribute;
        // <meta http-equiv="refresh" content="0;url=…"> navigates; descriptive meta content is plain text.
        if (Is(_tagName, "meta") && Is(name, "content") && (_sawHttpEquiv || !_sawName))
            return TemplateEncodingContext.UrlAttribute;
        if (SvgAnimationElements.Contains(_tagName) && SvgAnimationAttributes.Contains(name))
            return TemplateEncodingContext.UrlAttribute;
        return TemplateEncodingContext.Attribute;
    }

    private bool SameTag(HtmlMarkupState other) =>
        Is(_tagName, other._tagName) && _closingTag == other._closingTag && _sawName == other._sawName && _sawHttpEquiv == other._sawHttpEquiv;

    private static char SignificantPrevious(char c) => c is '/' or '*' ? c : '\0';

    private static bool IsCommentEndPrefix(string rest) =>
        rest.Length < 4 && ("-->".StartsWith(rest, StringComparison.Ordinal) || "--!>".StartsWith(rest, StringComparison.Ordinal));

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool StartsWith(string input, int index, string value) =>
        index + value.Length <= input.Length &&
        string.Compare(input, index, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0;
}
