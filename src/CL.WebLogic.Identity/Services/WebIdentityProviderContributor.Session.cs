using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Identity.Services;

public sealed partial class WebIdentityProviderContributor
{
    private static readonly string[] StandardClaims = ["sub", "iss", "aud", "exp", "iat", "auth_time", "nonce", "amr", "sid", "at_hash"];

    private sealed record LogoutRequest(string UserId, string? RedirectUri, string? State, string? ClientName);

    private WebResult Discovery()
    {
        var issuer = _endpoints.Issuer;
        static JsonArray Array(IEnumerable<string> values) => new([.. values.Select(v => JsonValue.Create(v))]);
        var body = new JsonObject
        {
            ["issuer"] = issuer,
            ["authorization_endpoint"] = _endpoints.Url("authorize"),
            ["pushed_authorization_request_endpoint"] = _endpoints.Url("par"),
            ["token_endpoint"] = _endpoints.Url("token"),
            ["userinfo_endpoint"] = _endpoints.Url("userinfo"),
            ["jwks_uri"] = issuer + WebOidcEndpoints.JwksPath,
            ["revocation_endpoint"] = _endpoints.Url("revoke"),
            ["introspection_endpoint"] = _endpoints.Url("introspect"),
            ["end_session_endpoint"] = _endpoints.Url("endsession"),
            ["scopes_supported"] = Array(_options.Scopes.Select(s => s.Name)),
            ["response_types_supported"] = Array(["code"]),
            ["response_modes_supported"] = Array(["query"]),
            ["grant_types_supported"] = Array(WebIdentityProviderOptions.KnownGrantTypes),
            ["subject_types_supported"] = Array(["public"]),
            ["id_token_signing_alg_values_supported"] = Array(["ES256"]),
            ["token_endpoint_auth_methods_supported"] = Array(["client_secret_basic", "client_secret_post", "none"]),
            ["revocation_endpoint_auth_methods_supported"] = Array(["client_secret_basic", "client_secret_post", "none"]),
            ["introspection_endpoint_auth_methods_supported"] = Array(["client_secret_basic", "client_secret_post"]),
            ["code_challenge_methods_supported"] = Array(["S256"]),
            ["prompt_values_supported"] = Array(["none", "login", "consent", "select_account"]),
            ["claims_supported"] = Array(StandardClaims.Concat(_options.Scopes.SelectMany(s => s.Claims)).Distinct(StringComparer.Ordinal)),
            ["claims_parameter_supported"] = false,
            ["request_parameter_supported"] = false,
            ["request_uri_parameter_supported"] = false,
            ["require_pushed_authorization_requests"] = false,
            ["authorization_response_iss_parameter_supported"] = true,
            ["backchannel_logout_supported"] = true,
            ["backchannel_logout_session_supported"] = true
        };
        return WebResult.Bytes(Encoding.UTF8.GetBytes(body.ToJsonString()), "application/json; charset=utf-8")
            .WithHeader("Cache-Control", "public, max-age=3600");
    }

    private async ValueTask<WebResult> JwksAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var jwks = await _keys.GetJwksAsync(cancellationToken).ConfigureAwait(false);
        return WebResult.Bytes(Encoding.UTF8.GetBytes(jwks.ToJsonString()), "application/jwk-set+json")
            .WithHeader("Cache-Control", "public, max-age=300");
    }

    private async ValueTask<WebResult> UserInfoAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        // Only the provider's own access token counts: the request identity could come from any bearer handler (an
        // external JWT from AddJwtBearer carries whatever grant_id and client_id claims its issuer put in), so the
        // token itself is checked again (grant active, account unchanged, issued on this tenant and issuer).
        var authorization = request.GetHeader("Authorization");
        var token = authorization is not null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : null;
        if (string.IsNullOrEmpty(token))
            return WebResult.Status(StatusCodes.Status401Unauthorized).WithHeader("WWW-Authenticate", "Bearer").WithHeader("Cache-Control", "no-store");
        var access = await _tokens.ValidateAccessTokenAsync(token, cancellationToken).ConfigureAwait(false);
        if (access?.User is not { } user)
            return WebResult.Status(StatusCodes.Status401Unauthorized).WithHeader("WWW-Authenticate", "Bearer error=\"invalid_token\"").WithHeader("Cache-Control", "no-store");
        if (!access.Scopes.Contains("openid", StringComparer.Ordinal))
            return WebResult.Status(StatusCodes.Status403Forbidden).WithHeader("WWW-Authenticate", "Bearer error=\"insufficient_scope\", scope=\"openid\"");
        var claims = new JsonObject { ["sub"] = user.Id };
        await _tokens.AddUserClaimsAsync(user, access.Scopes, claims, cancellationToken).ConfigureAwait(false);
        return Json(claims);
    }

    // RP-initiated logout: signs out at once with a valid id_token_hint for the signed-in user, else asks first.
    private async ValueTask<WebResult> EndSessionAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var p = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (p is null)
            return ErrorPage("The request repeats a parameter.");
        var hint = await _tokens.ReadIdTokenHintAsync(p.GetValueOrDefault("id_token_hint"), cancellationToken).ConfigureAwait(false);
        if (p.ContainsKey("id_token_hint") && hint is null)
            return ErrorPage("The sign-out request is not valid.");
        var hintClient = hint is { } h ? Audience(h) : null;
        var clientId = p.GetValueOrDefault("client_id");
        if (clientId is not null && hintClient is not null && clientId != hintClient)
            return ErrorPage("The sign-out request is not valid.");
        var client = await _clients.FindAsync(clientId ?? hintClient, request.Security.TenantId, cancellationToken).ConfigureAwait(false);
        var redirectUri = p.GetValueOrDefault("post_logout_redirect_uri");
        if (redirectUri is not null && (client is null || !client.PostLogoutRedirectUris.Contains(redirectUri, StringComparer.Ordinal)))
            return ErrorPage("The app's return address after signing out is not registered.");
        var state = p.GetValueOrDefault("state");

        var identity = request.Identity;
        var signedIn = identity.IsAuthenticated && identity.Scheme == WebAuthenticationSchemes.Session && identity.UserId is not null;
        if (!signedIn)
            return SignedOut(request, redirectUri, state);
        if (hint is { } claims && WebOidcTokenService.Text(claims, "sub") == identity.UserId)
        {
            await request.Auth.SignOutAsync(false, cancellationToken).ConfigureAwait(false);
            return SignedOut(request, redirectUri, state);
        }

        var ticket = _logoutProtector.Protect(JsonSerializer.Serialize(new LogoutRequest(identity.UserId!, redirectUri, state, client?.Name)), Now.AddMinutes(15));
        if (_options.LogoutTemplate is { } template)
        {
            return WebResult.Page(template, new Dictionary<string, object?>
            {
                ["confirm"] = true,
                ["client"] = client?.Name,
                ["user"] = identity.UserName,
                ["action"] = request.HttpContext.Request.PathBase + _endpoints.Path("endsession/confirm"),
                ["request"] = ticket
            }).WithHeader("Cache-Control", "no-store").WithHeader("X-Frame-Options", "DENY");
        }
        var body = new StringBuilder()
            .Append("<h1>Sign out?</h1><p>")
            .Append(client is null ? "An app" : WebUtility.HtmlEncode(client.Name))
            .Append(" asks to sign you out of ").Append(WebUtility.HtmlEncode(_config.Current.SiteName)).Append(".</p>")
            .Append("<form method=\"post\" action=\"").Append(Action(request, _endpoints.Path("endsession/confirm"))).Append("\">")
            .Append(CsrfField(request))
            .Append("<input type=\"hidden\" name=\"request\" value=\"").Append(WebUtility.HtmlEncode(ticket)).Append("\">")
            .Append("<button type=\"submit\" name=\"decision\" value=\"signout\">Sign out</button> ")
            .Append("<button type=\"submit\" name=\"decision\" value=\"stay\">Stay signed in</button></form>");
        return HtmlPage("Sign out?", body.ToString());
    }

    private async ValueTask<WebResult> ConfirmEndSessionAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        LogoutRequest? logout = null;
        try
        {
            if (form?.GetValueOrDefault("request") is { } ticket)
                logout = JsonSerializer.Deserialize<LogoutRequest>(_logoutProtector.Unprotect(ticket));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            logout = null;
        }
        if (logout is null)
            return ErrorPage("This sign-out request has expired.");
        if (form!.GetValueOrDefault("decision") != "signout")
            return WebResult.Redirect("/");
        if (request.Identity.UserId == logout.UserId)
            await request.Auth.SignOutAsync(false, cancellationToken).ConfigureAwait(false);
        return SignedOut(request, logout.RedirectUri, logout.State);
    }

    private WebResult SignedOut(WebRequestContext request, string? redirectUri, string? state)
    {
        if (redirectUri is not null)
            return RedirectTo(redirectUri, [("state", state)]);
        if (_options.LogoutTemplate is { } template)
            return WebResult.Page(template, new Dictionary<string, object?> { ["confirm"] = false }).WithHeader("Cache-Control", "no-store");
        return HtmlPage("Signed out", "<h1>You are signed out</h1><p><a href=\"" + WebUtility.HtmlEncode(request.HttpContext.Request.PathBase + "/") + "\">Continue</a></p>");
    }

    private static string? Audience(JsonElement claims) =>
        claims.TryGetProperty("aud", out var aud)
            ? aud.ValueKind switch
            {
                JsonValueKind.String => aud.GetString(),
                JsonValueKind.Array when aud.GetArrayLength() == 1 && aud[0].ValueKind == JsonValueKind.String => aud[0].GetString(),
                _ => null
            }
            : null;
}
