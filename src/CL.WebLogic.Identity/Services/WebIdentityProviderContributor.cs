using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Identity.Services;

/// <summary>The provider's endpoints: discovery, JWKS, authorize, PAR, token, userinfo, revocation, introspection, end session.</summary>
public sealed partial class WebIdentityProviderContributor : IWebContributor
{
    private const string Tag = "OpenID Connect";

    private readonly WebIdentityProviderOptions _options;
    private readonly WebOidcEndpoints _endpoints;
    private readonly WebOidcTokenService _tokens;
    private readonly IWebOidcGrantStore _store;
    private readonly WebSigningKeyRing _keys;
    private readonly IWebUserStore _users;
    private readonly IWebCsrfTokens _csrf;
    private readonly ITimeLimitedDataProtector _logoutProtector;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;
    private readonly WebOidcClients _clients;

    /// <summary>Creates the contributor.</summary>
    public WebIdentityProviderContributor(WebIdentityProviderOptions options, WebOidcEndpoints endpoints, WebOidcClients clients, WebOidcTokenService tokens, IWebOidcGrantStore store,
        WebSigningKeyRing keys, IWebUserStore users, IWebCsrfTokens csrf, IDataProtectionProvider protection, WebLogicConfigHolder config, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _csrf = csrf ?? throw new ArgumentNullException(nameof(csrf));
        ArgumentNullException.ThrowIfNull(protection);
        _logoutProtector = protection.CreateProtector("CL.WebLogic.Identity.Logout").ToTimeLimitedDataProtector();
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Descriptor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = "weblogic.identity",
        Name = "OpenID Connect provider",
        Kind = "System",
        Description = "Signs users in to other apps with the site's accounts."
    };

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Api(builder.Map(WebRouteKind.Api, WebOidcEndpoints.DiscoveryPath, (_, _) => ValueTask.FromResult(Discovery()), "GET"), "discovery");
        Api(builder.Map(WebRouteKind.Api, WebOidcEndpoints.JwksPath, JwksAsync, "GET"), "jwks");
        Page(builder.Map(WebRouteKind.Page, _endpoints.Path("authorize"), AuthorizeAsync, "GET", "POST"), "authorize").AllowCrossSitePost();
        Page(builder.Map(WebRouteKind.Page, _endpoints.Path("authorize/consent"), ConsentAsync, "POST"), "consent");
        Api(builder.Map(WebRouteKind.Api, _endpoints.Path("par"), PushAsync, "POST"), "par").AllowCrossSitePost();
        Api(builder.Map(WebRouteKind.Api, _endpoints.Path("token"), TokenAsync, "POST"), "token").AllowCrossSitePost();
        Api(builder.Map(WebRouteKind.Api, _endpoints.Path("userinfo"), UserInfoAsync, "GET", "POST"), "userinfo").AllowCrossSitePost();
        Api(builder.Map(WebRouteKind.Api, _endpoints.Path("revoke"), RevokeAsync, "POST"), "revoke").AllowCrossSitePost();
        Api(builder.Map(WebRouteKind.Api, _endpoints.Path("introspect"), IntrospectAsync, "POST"), "introspect").AllowCrossSitePost();
        Page(builder.Map(WebRouteKind.Page, _endpoints.Path("endsession"), EndSessionAsync, "GET", "POST"), "endsession").AllowCrossSitePost();
        Page(builder.Map(WebRouteKind.Page, _endpoints.Path("endsession/confirm"), ConfirmEndSessionAsync, "POST"), "endsession.confirm");
        return Task.CompletedTask;
    }

    private WebRouteBuilder Api(WebRouteBuilder route, string name)
    {
        route.AllowAnonymous().WithTags(Tag).WithName("weblogic.identity." + name).WithoutETag().WithRobots("noindex, nofollow");
        if (_options.CorsPolicy is { } cors && name is not ("authorize" or "consent"))
            route.WithCors(cors);
        return route;
    }

    private static WebRouteBuilder Page(WebRouteBuilder route, string name) =>
        route.AllowAnonymous().WithTags(Tag).WithName("weblogic.identity." + name).ExcludeFromOpenApi().WithoutETag().WithRobots("noindex, nofollow");

    // Request parameters (query for GET, form for POST); null when one is repeated (RFC 6749 section 3.1).
    private static async Task<Dictionary<string, string>?> ReadParametersAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        IEnumerable<KeyValuePair<string, StringValues>> source;
        if (HttpMethods.IsPost(request.Method))
        {
            if (!request.HttpContext.Request.HasFormContentType)
                return [];
            source = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            source = request.HttpContext.Request.Query;
        }
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, values) in source)
        {
            if (values.Count > 1)
                return null;
            if (!string.IsNullOrEmpty(values.ToString()))
                parameters[name] = values.ToString();
        }
        return parameters;
    }

    // Client authentication: client_secret_basic, client_secret_post, or none for public clients.
    private async ValueTask<(WebOidcClient? Client, WebResult? Error)> AuthenticateClientAsync(WebRequestContext request, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        string? id = null, secret = null;
        var usedBasic = false;
        var authorization = request.GetHeader("Authorization");
        if (authorization is not null && authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            usedBasic = true;
            string decoded;
            try
            {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
            }
            catch (FormatException)
            {
                return (null, ClientError(true));
            }
            var colon = decoded.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
                return (null, ClientError(true));
            id = WebUtility.UrlDecode(decoded[..colon]);
            secret = WebUtility.UrlDecode(decoded[(colon + 1)..]);
            if (form.ContainsKey("client_secret") || (form.TryGetValue("client_id", out var formId) && formId != id))
                return (null, OAuthError("invalid_request", "Use one client authentication method."));
        }
        else
        {
            id = form.GetValueOrDefault("client_id");
            secret = form.GetValueOrDefault("client_secret");
        }
        if (form.ContainsKey("client_assertion"))
            return (null, OAuthError("invalid_client", "Client assertions are not supported.", StatusCodes.Status401Unauthorized));

        var client = await _clients.FindAsync(id, request.Security.TenantId, cancellationToken).ConfigureAwait(false);
        if (client is null)
            return (null, ClientError(usedBasic));
        var ok = client.Type == WebOidcClientType.Confidential ? client.CheckSecret(secret) : secret is null;
        return ok ? (client, null) : (null, ClientError(usedBasic));
    }

    private static WebResult ClientError(bool usedBasic)
    {
        var result = OAuthError("invalid_client", "Client authentication failed.", StatusCodes.Status401Unauthorized);
        return usedBasic ? result.WithHeader("WWW-Authenticate", "Basic realm=\"oauth\"") : result;
    }

    internal static WebResult Json(JsonObject body, int status = StatusCodes.Status200OK) =>
        WebResult.Bytes(Encoding.UTF8.GetBytes(body.ToJsonString()), "application/json; charset=utf-8", status)
            .WithHeader("Cache-Control", "no-store")
            .WithHeader("Pragma", "no-cache");

    internal static WebResult OAuthError(string error, string description, int status = StatusCodes.Status400BadRequest) =>
        Json(new JsonObject { ["error"] = error, ["error_description"] = description }, status);

    private static WebResult ErrorPage(string message, int status = StatusCodes.Status400BadRequest) =>
        HtmlPage("Sign-in problem", "<h1>This sign-in cannot continue</h1><p>" + WebUtility.HtmlEncode(message) + "</p>", status);

    private static WebResult HtmlPage(string title, string body, int status = StatusCodes.Status200OK) =>
        WebResult.Html("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>"
            + WebUtility.HtmlEncode(title) + "</title></head><body><main>" + body + "</main></body></html>", status)
            .WithHeader("Cache-Control", "no-store")
            .WithHeader("X-Frame-Options", "DENY");

    private string CsrfField(WebRequestContext request) =>
        "<input type=\"hidden\" name=\"" + WebUtility.HtmlEncode(_config.Current.Security.Csrf.FieldName) + "\" value=\"" + WebUtility.HtmlEncode(_csrf.GetToken(request.HttpContext)) + "\">";

    private static string Action(WebRequestContext request, string path) => WebUtility.HtmlEncode(request.HttpContext.Request.PathBase + path);

    // redirect_uri with the parameters added (the URI is registered, so it is safe to send the browser there).
    private static WebResult RedirectTo(string uri, IEnumerable<(string Name, string? Value)> parameters)
    {
        var url = new StringBuilder(uri);
        var separator = uri.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        foreach (var (name, value) in parameters)
        {
            if (value is null)
                continue;
            url.Append(separator).Append(name).Append('=').Append(Uri.EscapeDataString(value));
            separator = '&';
        }
        return WebResult.ExternalRedirect(new Uri(url.ToString())).WithHeader("Cache-Control", "no-store");
    }
}
