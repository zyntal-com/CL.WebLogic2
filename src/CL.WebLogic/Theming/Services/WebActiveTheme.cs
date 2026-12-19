using CL.WebLogic.Theming.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// The theme of the current request: the first <see cref="IWebThemeSelector"/> that names an existing theme folder
/// next to the configured theme, otherwise the configured theme (<see cref="IWebThemeRoot"/>), with its parents.
/// The choice is made once per request.
/// </summary>
public sealed partial class WebActiveTheme
{
    private static readonly object ItemKey = new();

    private readonly IWebThemeRoot _root;
    private readonly WebThemeChain _chain;
    private readonly IHttpContextAccessor? _accessor;
    private readonly IWebThemeSelector[] _selectors;
    private readonly ILogger<WebActiveTheme>? _logger;

    /// <summary>Creates the service.</summary>
    public WebActiveTheme(IWebThemeRoot root, WebThemeChain chain, IEnumerable<IWebThemeSelector> selectors, IHttpContextAccessor? accessor = null, ILogger<WebActiveTheme>? logger = null)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _chain = chain ?? throw new ArgumentNullException(nameof(chain));
        _selectors = (selectors ?? throw new ArgumentNullException(nameof(selectors))).ToArray();
        _accessor = accessor;
        _logger = logger;
    }

    /// <summary>The theme of the current request (the configured theme outside a request).</summary>
    public WebThemeLayers Current => For(_accessor?.HttpContext);

    /// <summary>The configured theme, ignoring selectors.</summary>
    public WebThemeLayers Configured => _chain.Resolve(_root.RootPath);

    /// <summary>The theme of <paramref name="context"/>.</summary>
    public WebThemeLayers For(HttpContext? context)
    {
        if (context is null || _selectors.Length == 0)
            return Configured;
        if (context.Items.TryGetValue(ItemKey, out var known) && known is WebThemeLayers layers)
            return layers;

        layers = Select(context) ?? Configured;
        context.Items[ItemKey] = layers;
        return layers;
    }

    private WebThemeLayers? Select(HttpContext context)
    {
        foreach (var selector in _selectors)
        {
            if (selector.SelectTheme(context) is not { } name)
                continue;
            var configured = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_root.RootPath));
            var folder = Path.Combine(Path.GetDirectoryName(configured) ?? configured, name);
            if (!WebThemeManifestReader.IsFolderName(name) || !Directory.Exists(folder))
            {
                if (_logger is not null)
                    LogIgnored(_logger, name, selector.GetType().Name);
                continue;
            }
            return _chain.Resolve(folder);
        }
        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Theme selector {Selector} picked '{Theme}', which is not a theme folder next to the configured theme; ignored.")]
    private static partial void LogIgnored(ILogger logger, string theme, string selector);
}
