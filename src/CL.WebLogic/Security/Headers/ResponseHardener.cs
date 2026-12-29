using System.Runtime.CompilerServices;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Security.Models;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Headers;

/// <summary>
/// Writes the security headers when the response starts — after the handler ran — so a handler
/// cannot silently weaken them. The only way to change one is
/// <see cref="WebSecurityContext.OverrideHeader"/>, which is logged.
/// </summary>
public sealed class ResponseHardener
{
    private static readonly string[] ManagedHeaders =
    [
        "Content-Security-Policy", "Content-Security-Policy-Report-Only", "Strict-Transport-Security", "X-Content-Type-Options",
        "X-Frame-Options", "Referrer-Policy", "Permissions-Policy", "Cross-Origin-Opener-Policy", "Cross-Origin-Resource-Policy",
        "Reporting-Endpoints"
    ];

    // Routes with their own CSP additions: the policy is built once per route and settings revision.
    private readonly ConditionalWeakTable<WebRouteMetadata, RoutePolicy> _routePolicies = [];

    private readonly ICspNonceProvider _nonce;
    private readonly IWebLogicContext _context;
    private readonly string[] _loginOrigins;
    private RoutePolicy? _sitePolicy;

    /// <summary>Creates the hardener.</summary>
    public ResponseHardener(ICspNonceProvider nonce, IWebLogicContext context, IEnumerable<IWebExternalLoginProvider>? loginProviders = null)
    {
        _nonce = nonce ?? throw new ArgumentNullException(nameof(nonce));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _loginOrigins = (loginProviders ?? []).SelectMany(p => p.RedirectOrigins).Where(WebCspAdditions.IsValidSource)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Registers the header callback for the request.</summary>
    public void Register(WebSecurityContext security) =>
        security.HttpContext.Response.OnStarting(static state =>
        {
            var (hardener, ctx) = ((ResponseHardener, WebSecurityContext))state;
            hardener.Apply(ctx);
            return Task.CompletedTask;
        }, (this, security));

    /// <summary>Applies the headers (public for tests).</summary>
    public void Apply(WebSecurityContext security)
    {
        var httpContext = security.HttpContext;
        var headers = httpContext.Response.Headers;
        var settings = security.Settings;
        var config = settings.Config.Headers;

        // A page from the output cache has the nonce of the request that rendered it in its HTML. The body is
        // rewritten to a fresh nonce on the way out (WebCachedNonceMiddleware), and the policy names that one; when it
        // cannot be, the stored nonce is used. The carrier header never leaves the server.
        if (headers.ContainsKey(CspNonceProvider.CachedNonceHeader))
        {
            if (Caching.Services.WebLogicOutputCachePolicy.IsServedFromCache(httpContext))
                CspNonceProvider.SwapForCachedPage(httpContext, _nonce);
            headers.Remove(CspNonceProvider.CachedNonceHeader);
        }

        foreach (var name in ManagedHeaders)
        {
            if (headers.TryGetValue(name, out var handlerValue) && !security.HeaderOverrides.ContainsKey(name)
                && !(name == "X-Content-Type-Options" && handlerValue == "nosniff")) // the value the policy writes anyway
                _context.Logger.Debug($"Handler-set '{name}' replaced by the security policy [{httpContext.TraceIdentifier}]. Use request.Security.OverrideHeader to change it.");
        }

        headers.Remove("Content-Security-Policy");
        headers.Remove("Content-Security-Policy-Report-Only");
        if (CspBuilder.IsXmlDocument(httpContext.Response.ContentType))
        {
            // A sitemap or feed: the site policy would break the browser's XML viewer, and this one is stricter for it.
            if (CspBuilder.XmlDocument(config) is { } xml && settings.ContentSecurityPolicy is not null)
                headers[config.CspReportOnly ? "Content-Security-Policy-Report-Only" : "Content-Security-Policy"] = xml;
        }
        else if (PolicyFor(security) is { } csp)
        {
            var value = csp.Replace(CspBuilder.NoncePlaceholder, _nonce.GetNonce(httpContext), StringComparison.Ordinal);
            headers[config.CspReportOnly ? "Content-Security-Policy-Report-Only" : "Content-Security-Policy"] = value;
            if (CspBuilder.TrustedTypesReportOnly(config) is { } trustedTypes)
                headers["Content-Security-Policy-Report-Only"] = trustedTypes;
        }

        if (CspBuilder.ReportingEndpoints(config) is { } endpoints)
            headers["Reporting-Endpoints"] = endpoints;
        else
            headers.Remove("Reporting-Endpoints");

        if (Sessions.WebSessionCookies.IsSecure(httpContext) && settings.StrictTransportSecurity is { } hsts)
            headers["Strict-Transport-Security"] = hsts;
        else
            headers.Remove("Strict-Transport-Security");

        headers["X-Content-Type-Options"] = "nosniff";
        headers.Remove("X-Powered-By");
        Set(headers, "Referrer-Policy", config.ReferrerPolicy);
        Set(headers, "Permissions-Policy", config.PermissionsPolicy);
        // Browsers ignore it, with a console error, on a page whose origin they do not trust: plain HTTP off this machine.
        Set(headers, "Cross-Origin-Opener-Policy",
            Sessions.WebSessionCookies.IsSecure(httpContext) || IsLoopback(httpContext.Request.Host.Host) ? config.CrossOriginOpenerPolicy : "");
        Set(headers, "Cross-Origin-Resource-Policy", config.CrossOriginResourcePolicy);
        if (config.FrameAncestors.Count == 0)
            headers["X-Frame-Options"] = "DENY";
        else
            headers.Remove("X-Frame-Options");

        // Pages behind sign-in and WebLogic's own endpoints are never indexed, whatever the handler said; other routes
        // get their WithRobots directives unless the handler set the header itself.
        var route = security.Route;
        if ((route is not null && RequiresSignIn(route)) || httpContext.Request.Path.StartsWithSegments("/_weblogic", StringComparison.OrdinalIgnoreCase))
            headers["X-Robots-Tag"] = "noindex, nofollow";
        else if (route?.Robots is { } robots && !headers.ContainsKey("X-Robots-Tag"))
            headers["X-Robots-Tag"] = robots;

        // A page carrying a CSRF token is never cacheable, whatever the handler asked for: a shared
        // cache would hand one visitor's token (and pre-session cookie) to everyone.
        if (security.CsrfTokenIssued && headers.ContainsKey("Cache-Control")
            && !headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase))
            _context.Logger.Debug($"Cache-Control '{headers.CacheControl}' replaced by no-store: the response carries a CSRF token ({httpContext.Request.Path})");
        if ((security.Identity.IsAuthenticated && config.NoStoreWhenAuthenticated) || security.CsrfTokenIssued)
        {
            headers.CacheControl = "no-store";
            headers.Pragma = "no-cache";
        }

        // Nor is one made for this visitor alone (holding and booking times), for any cache on the way.
        if (Caching.Services.WebResponsePrivacy.IsMarkedPersonal(httpContext))
            headers.CacheControl = "private, no-store";

        foreach (var (name, value) in security.HeaderOverrides)
        {
            _context.Logger.Debug($"Security header '{name}' overridden for {httpContext.Request.Path} [{httpContext.TraceIdentifier}]");
            if (string.IsNullOrEmpty(value)) headers.Remove(name);
            else headers[name] = value;
        }
    }

    // "localhost", "*.localhost" and loopback addresses are trustworthy to browsers without TLS.
    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var address) && System.Net.IPAddress.IsLoopback(address));

    private static bool RequiresSignIn(WebRouteMetadata route) =>
        !route.AllowAnonymous || route.HasAccessRequirements;

    private static void Set(IHeaderDictionary headers, string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) headers.Remove(name);
        else headers[name] = value;
    }

    private string? PolicyFor(WebSecurityContext security)
    {
        var settings = security.Settings;
        if (settings.ContentSecurityPolicy is null)
            return null;
        var loginOrigins = settings.Config.Headers.ExternalLoginFormActions ? _loginOrigins : [];
        if (security.Route is not { CspAdditions.Count: > 0 } route)
        {
            if (loginOrigins.Length == 0)
                return settings.ContentSecurityPolicy;
            var site = _sitePolicy;
            if (site is not null && ReferenceEquals(site.Settings, settings))
                return site.Policy;
            var built = settings.BuildPolicy(WithLoginOrigins(null, loginOrigins));
            _sitePolicy = new RoutePolicy(settings, built);
            return built;
        }
        if (_routePolicies.TryGetValue(route, out var cached) && ReferenceEquals(cached.Settings, settings))
            return cached.Policy;
        var policy = settings.BuildPolicy(WithLoginOrigins(route.CspAdditions, loginOrigins));
        _routePolicies.AddOrUpdate(route, new RoutePolicy(settings, policy));
        return policy;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>>? WithLoginOrigins(IReadOnlyDictionary<string, IReadOnlyList<string>>? additions,
        string[] loginOrigins)
    {
        if (loginOrigins.Length == 0)
            return additions;
        var merged = additions is null
            ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            : new Dictionary<string, IReadOnlyList<string>>(additions, StringComparer.Ordinal);
        merged["form-action"] = merged.TryGetValue("form-action", out var existing) ? [.. existing, .. loginOrigins] : loginOrigins;
        return merged;
    }

    private sealed record RoutePolicy(WebSecuritySettings Settings, string? Policy);
}
