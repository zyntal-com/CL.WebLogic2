using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Localization.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.Templates.Escaping;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Client.Services;

/// <summary>
/// Writes <c>{weblogic_scripts}</c>: the configuration JSON block, the stylesheet, the client
/// bundle — fingerprinted URLs, SRI integrity and the request's CSP nonce.
/// No CSRF token is embedded (pages stay cacheable); the client fetches one on first use. A waiting
/// <see cref="WebFlash"/> message is taken and written as <c>flash</c> (the client shows it as a toast).
/// </summary>
public sealed class ClientScriptProvider : ITemplateScriptProvider
{
    private readonly ClientAssetCatalog _catalog;
    private readonly WebLogicConfigHolder _config;
    private readonly IHostEnvironment _environment;
    private readonly WebFlash? _flash;
    private readonly WebUiKitRegistry? _kits;
    private readonly ITemplateAssetUrlResolver? _assets;
    private readonly IWebTextLocalizer? _localizer;
    private readonly Lock _cacheLock = new();
    private JsonCache _json = new(null, null);

    /// <summary>Creates the provider with the client's English texts.</summary>
    public ClientScriptProvider(ClientAssetCatalog catalog, WebLogicConfigHolder config, IHostEnvironment environment, WebFlash? flash,
        WebUiKitRegistry? kits, ITemplateAssetUrlResolver? assets)
        : this(catalog, config, environment, flash, kits, assets, null)
    {
    }

    /// <summary>Creates the provider.</summary>
    public ClientScriptProvider(ClientAssetCatalog catalog, WebLogicConfigHolder config, IHostEnvironment environment, WebFlash? flash = null,
        WebUiKitRegistry? kits = null, ITemplateAssetUrlResolver? assets = null, IWebTextLocalizer? localizer = null)
    {
        _localizer = localizer;
        _kits = kits;
        _assets = assets;
        _flash = flash;
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    /// <inheritdoc/>
    public string GetScriptTags(HttpContext? httpContext, string nonce) => GetScriptTags(httpContext, nonce, null);

    /// <inheritdoc/>
    public string GetScriptTags(HttpContext? httpContext, string nonce, string? layout)
    {
        var config = _config.Current;
        var client = config.Client;
        if (!client.Enabled)
            return string.Empty;

        var basePath = httpContext?.Request.PathBase.Value ?? string.Empty;
        var module = !string.Equals(client.Format, "classic", StringComparison.OrdinalIgnoreCase);
        var html = new StringBuilder();

        html.Append("<script type=\"application/json\" id=\"wl-config\">")
            .Append(ConfigJson(basePath, client.Navigation, layout, httpContext is null ? null : _flash?.Take(httpContext)))
            .Append("</script>\n");

        if (client.IncludeStylesheet)
            AppendStylesheet(html, basePath, "weblogic.css");
        AppendScript(html, basePath, module ? "weblogic.esm.js" : "weblogic.js", module, nonce);
        return html.ToString().TrimEnd('\n');
    }

    /// <inheritdoc/>
    public string GetKitTags(HttpContext? httpContext, string nonce)
    {
        // Not part of the client: a site without it still needs its framework's CSS for the forms the server renders.
        if (_kits?.Current is not { } kit || _assets is null)
            return string.Empty;
        var basePath = httpContext?.Request.PathBase.Value ?? string.Empty;
        var html = new StringBuilder();
        foreach (var path in kit.Styles)
        {
            var url = Url(path);
            // As {asset:…} does: the page's render-blocking stylesheet gets a preload header (and Early Hints).
            Performance.Services.WebPerformanceHeaders.RecordAsset(httpContext, url);
            html.Append("<link rel=\"stylesheet\" href=\"").Append(Attr(url)).Append("\">\n");
        }
        foreach (var script in kit.Scripts)
        {
            html.Append(script.IsModule ? "<script type=\"module\"" : "<script defer").Append(" src=\"").Append(Attr(Url(script.Path))).Append('"');
            if (!string.IsNullOrEmpty(nonce))
                html.Append(" nonce=\"").Append(Attr(nonce)).Append('"');
            html.Append("></script>\n");
        }
        return html.ToString().TrimEnd('\n');

        // The same URLs {asset:…} writes: below PathBase, or on the CDN the theme configured.
        string Url(string path) => _assets.GetUrl(path) is var url && url.StartsWith('/') ? basePath + url : url;
    }

    /// <summary>The client configuration JSON (safe inside a script element).</summary>
    public string ConfigJson(string basePath, bool navigation) => ConfigJson(basePath, navigation, null);

    /// <summary>
    /// The client configuration JSON (safe inside a script element). <paramref name="layout"/> (the document's outermost
    /// template) lets partial navigation fall back to a full load when the next page uses another layout.
    /// </summary>
    public string ConfigJson(string basePath, bool navigation, string? layout) => ConfigJson(basePath, navigation, layout, null);

    /// <summary>The client configuration JSON with a one-shot <paramref name="flash"/> message (shown as a toast).</summary>
    public string ConfigJson(string basePath, bool navigation, string? layout, WebFlashMessage? flash)
    {
        // Everything but the flash message depends only on the active configuration, the base path, navigation and the
        // layout, so the serialized block is reused until the configuration is swapped. A flash is one-shot: never cached.
        // The localized texts follow the request's culture and can be edited while running: they are part of the key.
        var kit = _kits?.Current;
        var texts = ClientTexts.Localized(_localizer);
        if (flash is not null)
            return BuildConfigJson(_config.Current, kit, basePath, navigation, layout, flash, texts);

        var current = _config.Current;
        var cache = _json;
        if (!cache.IsFor(current, kit))
        {
            lock (_cacheLock)
            {
                if (!_json.IsFor(current, kit))
                    _json = new JsonCache(current, kit);
                cache = _json;
            }
        }
        if (cache.Entries.Count >= 256)
            cache.Entries.Clear();
        return cache.Entries.GetOrAdd((basePath, navigation, layout, ClientTexts.Key(texts)), static (key, state) =>
            state.Self.BuildConfigJson(state.Config, state.Kit, key.BasePath, key.Navigation, key.Layout, null, state.Texts), (Self: this, Config: current, Kit: kit, Texts: texts));
    }

    private sealed class JsonCache(WebLogicConfig? config, WebUiKit? kit)
    {
        public bool IsFor(WebLogicConfig current, WebUiKit? currentKit) => ReferenceEquals(config, current) && ReferenceEquals(kit, currentKit);

        public ConcurrentDictionary<(string BasePath, bool Navigation, string? Layout, string Texts), string> Entries { get; } = new();
    }

    private string BuildConfigJson(WebLogicConfig config, WebUiKit? kit, string basePath, bool navigation, string? layout, WebFlashMessage? flash,
        IReadOnlyDictionary<string, string>? texts)
    {
        var csrf = config.Security.Csrf;
        var realtime = config.Realtime;
        var payload = new Dictionary<string, object?>
        {
            ["version"] = _catalog.Version,
            ["basePath"] = basePath,
            ["csrfHeader"] = csrf.HeaderName,
            ["csrfField"] = csrf.FieldName,
            ["csrfUrl"] = "/_weblogic/csrf",
            ["navigation"] = navigation,
            ["reauthRedirect"] = config.Client.RedirectOnReauthentication,
            ["layout"] = layout,
            // Always written, so partial navigation replaces the previous page's kit. The client has "plain" built in.
            ["uiKit"] = kit is null || kit.Name == WebUiKitRegistry.Plain ? null : kit.Client,
            ["uiKitChain"] = kit?.Chain ?? [WebUiKitRegistry.Plain],
            ["debug"] = _environment.IsDevelopment(),
            // Always written, like uiKit: partial navigation must replace the previous page's culture.
            ["texts"] = texts,
            ["flash"] = flash is null ? null : new Dictionary<string, object?> { ["message"] = flash.Message, ["variant"] = flash.Variant },
            ["realtime"] = new Dictionary<string, object?>
            {
                ["enabled"] = realtime.Enabled,
                ["transport"] = realtime.WebSockets ? realtime.ClientTransport : "sse",
                ["sseUrl"] = "/_weblogic/realtime/sse",
                ["wsUrl"] = "/_weblogic/realtime/ws",
                ["autoConnect"] = realtime.Enabled && realtime.ClientAutoConnect
            }
        };
        // The default encoder escapes <, > and &, so the JSON cannot end the script element.
        return JsonSerializer.Serialize(payload, WebJson.Default);
    }

    private void AppendScript(StringBuilder html, string basePath, string name, bool module, string nonce)
    {
        var asset = _catalog.Get(name);
        if (asset is null)
            return;
        html.Append("<script");
        if (module)
            html.Append(" type=\"module\"");
        else
            html.Append(" defer");
        html.Append(" src=\"").Append(Attr(basePath + ClientAssetCatalog.PathPrefix + asset.HashedName)).Append('"')
            .Append(" integrity=\"").Append(Attr(asset.Integrity)).Append("\" crossorigin=\"anonymous\"");
        if (!string.IsNullOrEmpty(nonce))
            html.Append(" nonce=\"").Append(Attr(nonce)).Append('"');
        html.Append("></script>\n");
    }

    private void AppendStylesheet(StringBuilder html, string basePath, string name)
    {
        var asset = _catalog.Get(name);
        if (asset is null)
            return;
        html.Append("<link rel=\"stylesheet\" href=\"").Append(Attr(basePath + ClientAssetCatalog.PathPrefix + asset.HashedName))
            .Append("\" integrity=\"").Append(Attr(asset.Integrity)).Append("\" crossorigin=\"anonymous\">\n");
    }

    private static string Attr(string value) => TemplateEncoder.Html.Encode(value);
}
