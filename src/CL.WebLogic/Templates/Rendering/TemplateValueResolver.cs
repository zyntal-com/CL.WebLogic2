using System.Globalization;
using System.Security.Claims;
using CL.WebLogic.Templates.Ast;

namespace CL.WebLogic.Templates.Rendering;

/// <summary>Resolves selectors against the render context.</summary>
public static class TemplateValueResolver
{
    /// <summary>Resolves <paramref name="selector"/>.</summary>
    public static object? Resolve(TemplateRenderContext context, TemplateSelector selector) => selector.Scope switch
    {
        TemplateScope.None => ResolveRoot(context, selector),
        TemplateScope.Model => ResolveRoot(context, selector),
        TemplateScope.Item => ResolvePath(context.CurrentItem, selector),
        TemplateScope.Param => context.Params is null ? null : ResolvePath(context.Params, selector),
        TemplateScope.Loop => context.Loop?.Get(selector.Key),
        TemplateScope.Alias => selector.Alias is not null && context.Aliases is not null && context.Aliases.TryGetValue(selector.Alias, out var aliased)
            ? ResolvePath(aliased, selector)
            : null,
        TemplateScope.Query => context.HttpContext?.Request.Query.TryGetValue(selector.Key, out var q) == true && q.Count > 0 ? q[0] : null,
        TemplateScope.Route => context.HttpContext?.Request.RouteValues.TryGetValue(selector.Key, out var r) == true
            ? Convert.ToString(r, CultureInfo.InvariantCulture)
            : null,
        TemplateScope.Page => ResolvePage(context, selector.Key),
        TemplateScope.User => ResolveUser(context.HttpContext?.User, selector.Key),
        TemplateScope.Theme => context.Globals.TryGetValue("theme", out var theme) ? ResolvePath(theme, selector) : null,
        _ => null
    };

    private static object? ResolveRoot(TemplateRenderContext context, TemplateSelector selector)
    {
        var fromModel = ResolvePath(context.Model, selector);
        var value = fromModel ?? ResolvePath(context.Globals, selector);
        // A bare "item" the model does not have is the loop item, as in {item}. Decided here, not by the parser:
        // the loop may be in the template that included this partial.
        return value is null && context.Loop is not null && selector.Scope == TemplateScope.None
            && selector.Key.Equals("item", StringComparison.OrdinalIgnoreCase)
            ? context.CurrentItem
            : value;
    }

    private static object? ResolvePath(object? source, TemplateSelector selector) =>
        string.IsNullOrWhiteSpace(selector.Key) ? source : TemplatePathWalker.Resolve(source, selector.Segments);

    private static object? ResolvePage(TemplateRenderContext context, string key)
    {
        var request = context.HttpContext?.Request;
        return key.ToLowerInvariant() switch
        {
            "path" => request?.Path.Value,
            "path_base" => request?.PathBase.Value,
            "method" => request?.Method,
            "query_string" => request?.QueryString.Value,
            "is_https" => request?.IsHttps,
            "template" => context.TemplatePath,
            _ => context.Globals.TryGetValue(key, out var global) ? global : null
        };
    }

    private static object? ResolveUser(ClaimsPrincipal? user, string key)
    {
        if (user is null)
            return key.Equals("is_authenticated", StringComparison.OrdinalIgnoreCase) ? false : null;

        return key.ToLowerInvariant() switch
        {
            "is_authenticated" => user.Identity?.IsAuthenticated == true,
            "id" => user.FindFirst(ClaimTypes.NameIdentifier)?.Value,
            "name" => user.FindFirst(ClaimTypes.Name)?.Value ?? user.Identity?.Name,
            "email" => user.FindFirst(ClaimTypes.Email)?.Value,
            "groups" => user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList(),
            _ => user.FindFirst(key)?.Value
        };
    }
}
