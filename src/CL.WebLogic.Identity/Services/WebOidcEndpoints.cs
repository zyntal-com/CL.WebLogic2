using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Identity.Services;

/// <summary>The provider's issuer and endpoint URLs.</summary>
public sealed class WebOidcEndpoints
{
    /// <summary>Prefix of pushed authorization request handles.</summary>
    public const string RequestUriPrefix = "urn:ietf:params:oauth:request_uri:";

    /// <summary>Path of the discovery document.</summary>
    public const string DiscoveryPath = "/.well-known/openid-configuration";

    /// <summary>Path of the signing keys.</summary>
    public const string JwksPath = "/.well-known/jwks.json";

    private readonly WebIdentityProviderOptions _options;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebOidcIssuerResolver? _resolver;
    private readonly IHttpContextAccessor? _http;

    /// <summary>Creates the URL helper.</summary>
    public WebOidcEndpoints(WebIdentityProviderOptions options, WebLogicConfigHolder config, IWebOidcIssuerResolver? resolver = null, IHttpContextAccessor? http = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _resolver = resolver;
        _http = http;
    }

    /// <summary>True when an <see cref="IWebOidcIssuerResolver"/> is registered, so <c>PublicBaseUrl</c> is not the issuer of every request.</summary>
    public bool HasIssuerResolver => _resolver is not null;

    /// <summary>The issuer for the current request: that of its tenant when there is a resolver, else <c>PublicBaseUrl</c>.</summary>
    public string Issuer => IssuerFor(RequestTenantId);

    /// <summary>The tenant of the current request; null outside a request or when the request has no tenant.</summary>
    public string? RequestTenantId => _http?.HttpContext is { } context ? WebSecurityContext.Get(context)?.TenantId : null;

    /// <summary>
    /// The issuer for <paramref name="tenantId"/> (for work outside a request, such as logout notices): the resolver's
    /// answer, else <c>PublicBaseUrl</c> without a trailing slash.
    /// </summary>
    public string IssuerFor(string? tenantId)
    {
        var issuer = (tenantId is null ? null : _resolver?.IssuerFor(tenantId)) ?? _config.Current.PublicBaseUrl;
        issuer = issuer.Trim().TrimEnd('/');
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0
            || (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback && !uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The identity provider needs PublicBaseUrl (or a tenant issuer): an https URL without query or fragment (it is the issuer; http is allowed only for localhost and *.localhost).");
        return issuer;
    }

    /// <summary>The audience of JWT access tokens.</summary>
    public string AccessTokenAudience => _options.AccessTokenAudience ?? Issuer;

    /// <summary>The local path of the endpoint <paramref name="name"/> (authorize, token…).</summary>
    public string Path(string name) => _options.PathPrefix + "/" + name;

    /// <summary>The absolute URL of the endpoint <paramref name="name"/>.</summary>
    public string Url(string name) => Issuer + Path(name);
}
