using System.Runtime.CompilerServices;
using System.Text;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Theming.Models;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Applies the site's <c>Theme.Settings</c> to the settings a theme declares. A value that does not match its
/// setting's type, or names a setting the theme does not declare, is refused (logged once per configuration) and the
/// default is used, so only checked values ever reach CSS.
/// </summary>
public sealed partial class WebThemeSettings
{
    private readonly ConditionalWeakTable<WebThemeLayers, Cached> _cache = new();
    private readonly WebLogicConfigHolder _config;
    private readonly ILogger<WebThemeSettings>? _logger;

    /// <summary>Creates the service.</summary>
    public WebThemeSettings(WebLogicConfigHolder config, ILogger<WebThemeSettings>? logger = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger;
    }

    /// <summary>The settings of <paramref name="layers"/> with the configured values.</summary>
    public WebThemeSettingsSnapshot For(WebThemeLayers layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var config = _config.Current;
        if (_cache.TryGetValue(layers, out var cached) && ReferenceEquals(cached.Config, config))
            return cached.Snapshot;

        var snapshot = Build(layers.Settings, config.Theme.Settings);
        if (_logger is not null)
            foreach (var name in snapshot.Refused)
                LogRefused(_logger, name, Path.GetFileName(layers.RootPath));
        _cache.AddOrUpdate(layers, new Cached(config, snapshot));
        return snapshot;
    }

    /// <summary>Applies <paramref name="values"/> to <paramref name="definitions"/>.</summary>
    public static WebThemeSettingsSnapshot Build(IReadOnlyDictionary<string, WebThemeSettingDefinition> definitions, IReadOnlyDictionary<string, string>? values)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var refused = new List<string>();
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var css = new StringBuilder();
        foreach (var (name, definition) in definitions.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var value = definition.Default;
            if (values is not null && values.TryGetValue(name, out var configured))
            {
                if (WebThemeSettingValues.IsValid(definition, configured))
                    value = configured;
                else
                    refused.Add(name);
            }
            result[name] = definition.Type == WebThemeSettingType.Boolean ? value == "true" : value;
            if (definition.IsCss)
                css.Append("--theme-").Append(Kebab(name)).Append(':').Append(value).Append(';');
        }
        if (values is not null)
            refused.AddRange(values.Keys.Where(k => !definitions.ContainsKey(k)).Order(StringComparer.Ordinal));
        return new WebThemeSettingsSnapshot(result, css.Length == 0 ? string.Empty : ":root{" + css + "}", refused);
    }

    /// <summary><c>primaryColor</c> → <c>primary-color</c> (the CSS custom property is <c>--theme-primary-color</c>).</summary>
    public static string Kebab(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var builder = new StringBuilder(name.Length + 4);
        foreach (var c in name)
        {
            if (char.IsAsciiLetterUpper(c))
            {
                if (builder.Length > 0)
                    builder.Append('-');
                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                builder.Append(c == '_' ? '-' : c);
            }
        }
        return builder.ToString();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Theme setting '{Setting}' of theme '{Theme}' has an invalid or undeclared value in theme.settings; the default is used.")]
    private static partial void LogRefused(ILogger logger, string setting, string theme);

    private sealed record Cached(WebLogicConfig Config, WebThemeSettingsSnapshot Snapshot);
}
