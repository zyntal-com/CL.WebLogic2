using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Security.RateLimiting;
using CL.WebLogic.Security.Services;

namespace CL.WebLogic.Security.Models;

/// <summary>
/// Security config compiled once per config revision: parsed networks, rate rules, the CSP
/// template and the HSTS value. Services read it per request and never keep it.
/// </summary>
public sealed class WebSecuritySettings
{
    private WebSecuritySettings(WebLogicConfig config, long revision)
    {
        var security = config.Security;
        Config = security;
        Revision = revision;
        PublicBaseUri = Uri.TryCreate(config.PublicBaseUrl, UriKind.Absolute, out var uri) ? uri : null;
        DisabledStages = new HashSet<string>(security.DisabledStages, StringComparer.OrdinalIgnoreCase);
        TrustedProxies = IpNetworkParser.ParseAll(security.ForwardedHeaders.TrustedProxies.Concat(security.ForwardedHeaders.TrustedNetworks));
        AllowNetworks = IpNetworkParser.ParseAll(security.IpRules.Allow);
        DenyNetworks = IpNetworkParser.ParseAll(security.IpRules.Deny);
        AllowedHosts = new HostMatcher(security.Hosts.AllowedHosts);
        SiteOrigins = new HashSet<string>(config.SiteOrigins.Prepend(config.PublicBaseUrl).Select(NormalizeOrigin).Where(o => o.Length > 0), StringComparer.Ordinal);
        GlobalRateLimit = new RateLimitRule("global", security.RateLimits.GlobalPermitsPerMinute + security.RateLimits.GlobalBurst,
            security.RateLimits.GlobalPermitsPerMinute / 60d, RateLimitPartition.Ip);
        BotRateLimit = config.Bots.VerifiedPermitsPerMinute > 0
            ? new RateLimitRule("bot", config.Bots.VerifiedPermitsPerMinute, config.Bots.VerifiedPermitsPerMinute / 60d, RateLimitPartition.Bot)
            : null;
        RateLimitPolicies = RateLimitConfig.BuiltInPolicies().Concat(security.RateLimits.Policies)
            .Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => RateLimitRule.From(g.Last()), StringComparer.OrdinalIgnoreCase);
        var assetsOrigin = ThemeConfig.AssetsOrigin(config.Theme.AssetsBaseUrl);
        _assetSources = assetsOrigin is null
            ? null
            : new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["script-src"] = [assetsOrigin], ["style-src"] = [assetsOrigin], ["font-src"] = [assetsOrigin], ["img-src"] = [assetsOrigin]
            };
        ContentSecurityPolicy = BuildPolicy(null);
        StrictTransportSecurity = BuildHsts(security.Https);
    }

    /// <summary>The source config section.</summary>
    public SecurityConfig Config { get; }

    /// <summary>Config revision these settings were compiled from.</summary>
    public long Revision { get; }

    /// <summary><c>PublicBaseUrl</c>, when configured — the only source for absolute redirects.</summary>
    public Uri? PublicBaseUri { get; }

    /// <summary>Disabled stage names.</summary>
    public IReadOnlySet<string> DisabledStages { get; }

    /// <summary>Proxies allowed to set forwarded headers.</summary>
    public IReadOnlyList<IPNetwork> TrustedProxies { get; }

    /// <summary>Allow list (empty = everyone).</summary>
    public IReadOnlyList<IPNetwork> AllowNetworks { get; }

    /// <summary>Deny list.</summary>
    public IReadOnlyList<IPNetwork> DenyNetworks { get; }

    /// <summary>Accepted hosts.</summary>
    public HostMatcher AllowedHosts { get; }

    /// <summary><c>PublicBaseUrl</c>'s origin and <c>SiteOrigins</c>, normalized (see <see cref="NormalizeOrigin"/>).</summary>
    public IReadOnlySet<string> SiteOrigins { get; }

    /// <summary>The global per-IP rule.</summary>
    public RateLimitRule GlobalRateLimit { get; }

    /// <summary>The bucket of each verified crawler (<c>bots.verifiedPermitsPerMinute</c>), or null to use the per-IP rule.</summary>
    public RateLimitRule? BotRateLimit { get; }

    /// <summary>Named route policies.</summary>
    public IReadOnlyDictionary<string, RateLimitRule> RateLimitPolicies { get; }

    /// <summary>CSP with a <c>{nonce}</c> placeholder, or null when disabled.</summary>
    public string? ContentSecurityPolicy { get; }

    private readonly Dictionary<string, IReadOnlyList<string>>? _assetSources;

    /// <summary>
    /// Builds the CSP with a route's extra sources, plus the origin of <c>Theme.AssetsBaseUrl</c> when set; null when
    /// CSP is disabled.
    /// </summary>
    public string? BuildPolicy(IReadOnlyDictionary<string, IReadOnlyList<string>>? additions)
    {
        if (_assetSources is null)
            return CspBuilder.Build(Config.Headers, additions);
        var merged = new Dictionary<string, IReadOnlyList<string>>(_assetSources, StringComparer.Ordinal);
        if (additions is not null)
            foreach (var (directive, sources) in additions)
                merged[directive] = merged.TryGetValue(directive, out var existing) ? [.. existing, .. sources] : sources;
        return CspBuilder.Build(Config.Headers, merged);
    }

    /// <summary>HSTS header value, or null when disabled.</summary>
    public string? StrictTransportSecurity { get; }

    /// <summary>
    /// True when the path is a probe path or below one (exempt from host filtering and HTTPS
    /// redirection). Matches whole segments: <c>/health</c> covers <c>/health/live</c>, not <c>/healthcare</c>.
    /// </summary>
    public bool IsProbePath(string? path) =>
        path is not null && Config.ProbePaths.Any(p =>
        {
            var probe = p.TrimEnd('/');
            return path.StartsWith(probe, StringComparison.OrdinalIgnoreCase)
                && (path.Length == probe.Length || path[probe.Length] == '/');
        });

    /// <summary>Compiles <paramref name="config"/>.</summary>
    public static WebSecuritySettings Compile(WebLogicConfig config, long revision) => new(config, revision);

    /// <summary><c>scheme://host[:port]</c> in lower case, or empty when not an absolute http(s) URL.</summary>
    public static string NormalizeOrigin(string? origin) =>
        Uri.TryCreate(origin?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant()
            : string.Empty;

    private static string? BuildHsts(HttpsConfig https)
    {
        if (!https.Hsts)
            return null;
        var value = "max-age=" + (https.HstsMaxAgeDays * 86400L).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (https.HstsIncludeSubDomains) value += "; includeSubDomains";
        if (https.HstsPreload) value += "; preload";
        return value;
    }
}
