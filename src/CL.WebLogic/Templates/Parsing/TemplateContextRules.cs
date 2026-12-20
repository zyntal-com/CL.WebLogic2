using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Escaping;

namespace CL.WebLogic.Templates.Parsing;

/// <summary>
/// Which template values may appear in which markup context. Violations are parse errors, so
/// an unsafe template fails at load time instead of producing an injectable page.
/// </summary>
internal static class TemplateContextRules
{
    /// <summary>Returns an error message when a value token is not allowed in <paramref name="context"/>, else null.</summary>
    public static string? ValidateToken(TemplateEncodingContext context, IReadOnlyList<TemplateFilter> filters, bool raw, bool inScriptString = false, bool inTemplateLiteral = false)
    {
        if (raw)
            return null;

        var last = filters.Count > 0 ? filters[^1].Name : string.Empty;
        return context switch
        {
            TemplateEncodingContext.TagBody =>
                "Template values cannot be written inside a tag outside an attribute value (or right after '<', '</' or '<!').",
            TemplateEncodingContext.UnquotedAttribute =>
                "Template values in attributes must be inside a quoted attribute value.",
            TemplateEncodingContext.EventHandler =>
                "Template values cannot be written into inline event handlers (on*). Use data-* attributes and a script module.",
            // Neither encoder makes ${…} inert inside a `…` template literal.
            TemplateEncodingContext.Script when inTemplateLiteral =>
                "Template values cannot be written inside a JavaScript template literal (`…`); use a '…' string with |js or a |json value.",
            TemplateEncodingContext.Script when !IsOneOf(last, "json", "js") =>
                "Template values inside <script> must end with |json or |js.",
            // |json writes its own quotes around strings, which would close the surrounding literal.
            TemplateEncodingContext.Script when IsOneOf(last, "json") && inScriptString =>
                "|json produces a JavaScript value with its own quotes; remove the surrounding quotes or use |js.",
            // |js escapes for a string literal; outside quotes the value would be code.
            TemplateEncodingContext.Script when IsOneOf(last, "js") && !inScriptString =>
                "|js is only safe inside a quoted JavaScript string; outside quotes use |json.",
            TemplateEncodingContext.Style when !IsOneOf(last, "css") =>
                "Template values inside <style> must end with |css.",
            _ => null
        };
    }

    /// <summary>Returns an error when a URL/text-producing directive (asset, t) is not allowed here, else null.</summary>
    public static string? ValidateTextDirective(TemplateEncodingContext context, string directive) => context switch
    {
        TemplateEncodingContext.Html or TemplateEncodingContext.Comment or TemplateEncodingContext.Attribute
            or TemplateEncodingContext.UrlAttribute or TemplateEncodingContext.ImageUrlAttribute => null,
        _ => $"{{{directive}:…}} can only be used in element text or a quoted attribute value."
    };

    /// <summary>
    /// Returns an error when a markup-producing directive (or a block boundary) is not in element text, else null.
    /// Comments, attributes, tags and the text of script, style, textarea, title and similar elements are not
    /// element text: the markup would be parsed differently there.
    /// </summary>
    public static string? ValidateMarkupDirective(bool inText, string directive) =>
        inText ? null : $"{{{directive}}} produces markup and can only be used in element text (not in a tag, attribute, comment, or script, style, textarea or title element).";

    private static bool IsOneOf(string value, params string[] names) =>
        names.Any(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase));
}
