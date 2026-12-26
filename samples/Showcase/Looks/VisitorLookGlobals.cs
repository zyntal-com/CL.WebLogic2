using CL.WebLogic.Templates.Rendering;

namespace Showcase.Looks;

/// <summary>Gives every template the visitor's look, so the layout (and the error pages) can write it on <c>&lt;html&gt;</c>.</summary>
public sealed class VisitorLookGlobals : ITemplateGlobalsProvider
{
    /// <inheritdoc/>
    public void Contribute(IDictionary<string, object?> globals, HttpContext? httpContext)
    {
        ArgumentNullException.ThrowIfNull(globals);
        var theme = VisitorLook.Theme(httpContext);
        globals["look_theme"] = theme.Name;
        globals["look_title"] = theme.Title;
        globals["look_scheme"] = VisitorLook.Scheme(httpContext);
        var size = VisitorLook.Size(httpContext);
        globals["look_size"] = size;
        globals["look_sizes"] = LookCatalog.Sizes.Select(s => new { s.Name, s.Title, Current = s.Name == size }).ToList();
        globals["look_themes"] = LookCatalog.Themes.Select(t => new { t.Name, t.Title, Current = t == theme }).ToList();
        globals["area"] = (httpContext?.Request.Path.Value ?? "/").Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "overview";
    }
}
