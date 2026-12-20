using System.Net;
using System.Text;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Identity;

namespace CL.WebLogic.Identity.Services;

public sealed partial class WebIdentityProviderContributor
{
    private const string PendingParameter = "pending";
    private static readonly string[] PromptValues = ["none", "login", "consent", "select_account"];

    // The largest max_age accepted (about 68 years): anything above is refused as invalid_request.
    private const long MaxAgeLimit = int.MaxValue;

    // An authorization request that failed: a page when the redirect URI is not trusted yet, else an error redirect.
    private sealed record Checked(WebOidcAuthorizationRequest? Request, string? PageError, string? Error, string? Description, string? RedirectUri, string? State);

    private async ValueTask<WebResult> AuthorizeAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var parameters = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (parameters is null)
            return ErrorPage("The request repeats a parameter.");
        var now = Now;
        string? handle = null;
        WebOidcAuthorizationRequest authorization;
        if (parameters.TryGetValue(PendingParameter, out var pendingHandle))
        {
            var pending = await _store.FindPendingAsync(WebOidcCrypto.Hash(pendingHandle), now, cancellationToken).ConfigureAwait(false);
            if (pending is null || pending.Pushed)
                return ErrorPage("This sign-in request has expired. Start again from the app.");
            authorization = pending.Request;
            handle = pendingHandle;
        }
        else
        {
            var client = await _clients.FindAsync(parameters.GetValueOrDefault("client_id"), request.Security.TenantId, cancellationToken).ConfigureAwait(false);
            if (client is null)
                return ErrorPage("The app is not known.");
            Checked result;
            if (parameters.TryGetValue("request_uri", out var requestUri))
            {
                var pushed = requestUri.StartsWith(WebOidcEndpoints.RequestUriPrefix, StringComparison.Ordinal)
                    ? await _store.TakePendingAsync(WebOidcCrypto.Hash(requestUri[WebOidcEndpoints.RequestUriPrefix.Length..]), now, cancellationToken).ConfigureAwait(false)
                    : null;
                if (pushed is null || !pushed.Pushed || pushed.Request.ClientId != client.ClientId)
                    return ErrorPage("This sign-in request has expired or is not valid. Start again from the app.");
                result = new Checked(pushed.Request, null, null, null, null, null);
            }
            else
            {
                result = Check(client, parameters);
                if (result.Request is not null && client.RequirePushedAuthorization)
                    result = result with { Request = null, Error = "invalid_request", Description = "This client must use pushed authorization requests.", RedirectUri = result.Request.RedirectUri, State = result.Request.State };
            }
            if (result.PageError is not null)
                return ErrorPage(result.PageError);
            if (result.Request is null)
                return ErrorRedirect(result.RedirectUri!, result.State, result.Error!, result.Description!);
            authorization = result.Request;
        }

        var registered = await _clients.FindAsync(authorization.ClientId, request.Security.TenantId, cancellationToken).ConfigureAwait(false);
        return registered is null
            ? ErrorPage("The app is not known.")
            : await ContinueAsync(request, registered, authorization, handle, cancellationToken).ConfigureAwait(false);
    }

    // Checks an authorization request's parameters for the client.
    private static Checked Check(WebOidcClient client, Dictionary<string, string> p)
    {
        var redirectUri = p.GetValueOrDefault("redirect_uri");
        if (redirectUri is null || !client.RedirectUris.Contains(redirectUri, StringComparer.Ordinal))
            return new Checked(null, "The app's return address is not registered.", null, null, null, null);
        var state = p.GetValueOrDefault("state");
        Checked Fail(string error, string description) => new(null, null, error, description, redirectUri, state);

        if (p.ContainsKey("request"))
            return Fail("request_not_supported", "Request objects are not supported; use pushed authorization requests.");
        if (p.GetValueOrDefault("response_type") != "code")
            return Fail("unsupported_response_type", "Only response_type=code is supported.");
        if (p.TryGetValue("response_mode", out var mode) && mode != "query")
            return Fail("invalid_request", "Only response_mode=query is supported.");
        if (!client.GrantTypes.Contains("authorization_code", StringComparer.Ordinal))
            return Fail("unauthorized_client", "The client may not use authorization codes.");
        var scopes = WebOidcTokenService.SplitScopes(p.GetValueOrDefault("scope") ?? "");
        if (scopes.Count == 0 || scopes.Any(s => !client.AllowedScopes.Contains(s, StringComparer.Ordinal)))
            return Fail("invalid_scope", "A requested scope is not allowed for this client.");
        if (p.GetValueOrDefault("code_challenge_method") != "S256" || !WebOidcCrypto.IsChallenge(p.GetValueOrDefault("code_challenge")))
            return Fail("invalid_request", "PKCE with code_challenge_method=S256 is required.");
        if (state is { Length: > 4096 } || p.GetValueOrDefault("nonce") is { Length: > 512 })
            return Fail("invalid_request", "state or nonce is too long.");
        var prompt = WebOidcTokenService.SplitScopes(p.GetValueOrDefault("prompt") ?? "");
        if (prompt.Any(v => !PromptValues.Contains(v)) || (prompt.Contains("none") && prompt.Count > 1))
            return Fail("invalid_request", "prompt is not valid.");
        long? maxAge = null;
        if (p.TryGetValue("max_age", out var maxAgeText))
        {
            // Bounded, so the arithmetic on it cannot overflow (it used to be a 500).
            if (!long.TryParse(maxAgeText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                || seconds > MaxAgeLimit)
                return Fail("invalid_request", "max_age must be a number of seconds (at most " + MaxAgeLimit + ").");
            maxAge = seconds;
        }
        return new Checked(new WebOidcAuthorizationRequest
        {
            ClientId = client.ClientId,
            RedirectUri = redirectUri,
            Scopes = scopes,
            State = state,
            Nonce = p.GetValueOrDefault("nonce"),
            CodeChallenge = p["code_challenge"],
            // select_account means "let me pick again": with one account per browser that is signing in again.
            Prompt = [.. prompt.Select(v => v == "select_account" ? "login" : v).Distinct(StringComparer.Ordinal)],
            MaxAge = maxAge
        }, null, null, null, null, null);
    }

    private async Task<WebResult> ContinueAsync(WebRequestContext request, WebOidcClient client, WebOidcAuthorizationRequest authorization, string? handle, CancellationToken cancellationToken)
    {
        var now = Now;
        var identity = request.Identity;
        var signedIn = identity.IsAuthenticated && identity.Scheme == WebAuthenticationSchemes.Session && identity.UserId is not null;
        var stale = IsStale(request, authorization, now);
        if (!signedIn || stale)
        {
            if (authorization.Prompt.Contains("none"))
                return ErrorRedirect(authorization, "login_required", "The user is not signed in.");
            if (signedIn && authorization.SentToSignIn)
                return ErrorRedirect(authorization, "login_required", "The user did not sign in again.");
            var next = authorization with
            {
                SentToSignIn = true,
                // The sign-in this sends the user to satisfies prompt=login and max_age (even max_age=0).
                AuthenticatedAfter = stale || authorization.MaxAge is not null ? now.AddSeconds(-1) : authorization.AuthenticatedAfter,
                Prompt = [.. authorization.Prompt.Where(v => v != "login")]
            };
            var nextHandle = await SavePendingAsync(next, handle, cancellationToken).ConfigureAwait(false);
            return SignInRedirect(nextHandle, reauthenticate: signedIn);
        }

        var user = await _users.FindByIdAsync(identity.UserId!, cancellationToken).ConfigureAwait(false);
        if (user is null || user.IsDisabled || user.SuspendedUntil > now)
            return ErrorRedirect(authorization, "access_denied", "The account cannot be used.");

        if (client.RequireConsent)
        {
            var consent = await _store.FindConsentAsync(user.Id, client.ClientId, cancellationToken).ConfigureAwait(false);
            var missing = consent is null || authorization.Scopes.Any(s => !consent.Scopes.Contains(s, StringComparer.Ordinal));
            if (missing || authorization.Prompt.Contains("consent"))
            {
                if (authorization.Prompt.Contains("none"))
                    return ErrorRedirect(authorization, "consent_required", "The user has not approved this app.");
                var consentHandle = handle ?? await SavePendingAsync(authorization, null, cancellationToken).ConfigureAwait(false);
                return ConsentPage(request, client, authorization, user, consentHandle);
            }
        }
        return await IssueCodeAsync(request, client, authorization, user, handle, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> ConsentAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (form?.GetValueOrDefault("request") is not { } handle)
            return ErrorPage("The approval form is incomplete.");
        var pending = await _store.FindPendingAsync(WebOidcCrypto.Hash(handle), Now, cancellationToken).ConfigureAwait(false);
        var client = pending is null || pending.Pushed ? null : await _clients.FindAsync(pending.Request.ClientId, request.Security.TenantId, cancellationToken).ConfigureAwait(false);
        if (pending is null || client is null)
            return ErrorPage("This sign-in request has expired. Start again from the app.");
        var authorization = pending.Request;
        var identity = request.Identity;
        if (!identity.IsAuthenticated || identity.Scheme != WebAuthenticationSchemes.Session || identity.UserId is null)
            return SignInRedirect(handle, reauthenticate: false);
        // Only a request that was shown the approval page may be approved, and a request still waiting
        // for the user to sign in again (prompt=login, max_age) needs that sign-in first.
        if (!client.RequireConsent || authorization.Prompt.Contains("none"))
            return ErrorPage("This app does not ask for approval. Start again from the app.");
        if (IsStale(request, authorization, Now))
            return SignInRedirect(handle, reauthenticate: true);

        if (form.GetValueOrDefault("decision") != "allow")
        {
            await _store.TakePendingAsync(pending.HandleHash, Now, cancellationToken).ConfigureAwait(false);
            return ErrorRedirect(authorization, "access_denied", "The user did not allow access.");
        }
        var user = await _users.FindByIdAsync(identity.UserId!, cancellationToken).ConfigureAwait(false);
        if (user is null || user.IsDisabled || user.SuspendedUntil > Now)
            return ErrorRedirect(authorization, "access_denied", "The account cannot be used.");
        var existing = await _store.FindConsentAsync(user.Id, client.ClientId, cancellationToken).ConfigureAwait(false);
        await _store.SaveConsentAsync(new WebOidcConsent
        {
            UserId = user.Id,
            ClientId = client.ClientId,
            Scopes = [.. (existing?.Scopes ?? []).Union(authorization.Scopes, StringComparer.Ordinal)],
            GrantedAt = Now
        }, cancellationToken).ConfigureAwait(false);
        return await IssueCodeAsync(request, client, authorization, user, handle, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WebResult> IssueCodeAsync(WebRequestContext request, WebOidcClient client, WebOidcAuthorizationRequest authorization, WebUser user, string? handle, CancellationToken cancellationToken)
    {
        var now = Now;
        // Spend the pending request first: of two concurrent requests with one handle only one gets a code.
        if (handle is not null && await _store.TakePendingAsync(WebOidcCrypto.Hash(handle), now, cancellationToken).ConfigureAwait(false) is null)
            return ErrorPage("This sign-in request has expired. Start again from the app.");
        var identity = request.Identity;
        var offline = authorization.Scopes.Contains("offline_access", StringComparer.Ordinal) && client.GrantTypes.Contains("refresh_token", StringComparer.Ordinal);
        var sessionCreated = request.Session.CreatedAt;
        var grant = new WebOidcGrant
        {
            Id = WebOidcCrypto.NewId(),
            ClientId = client.ClientId,
            UserId = user.Id,
            Scopes = authorization.Scopes,
            SessionId = sessionCreated is { } created ? WebOidcCrypto.SessionId(_endpoints.IssuerFor(client.TenantId), user.Id, created) : null,
            AuthTime = identity.AuthenticatedAt ?? sessionCreated ?? now,
            AuthenticationMethods = identity.AuthenticationMethods,
            SecurityStamp = user.SecurityStamp,
            // Its tokens are valid only here: on this tenant, at this issuer.
            TenantId = request.Security.TenantId,
            Issuer = _endpoints.Issuer,
            CreatedAt = now,
            ExpiresAt = now + (offline ? _options.RefreshTokenLifetime : _options.AuthorizationCodeLifetime + (client.AccessTokenLifetime ?? _options.AccessTokenLifetime))
        };
        await _store.SaveGrantAsync(grant, cancellationToken).ConfigureAwait(false);
        var code = WebOidcCrypto.NewHandle();
        await _store.SaveCodeAsync(new WebOidcAuthorizationCode
        {
            CodeHash = WebOidcCrypto.Hash(code),
            GrantId = grant.Id,
            ClientId = client.ClientId,
            RedirectUri = authorization.RedirectUri,
            CodeChallenge = authorization.CodeChallenge,
            Nonce = authorization.Nonce,
            ExpiresAt = now + _options.AuthorizationCodeLifetime
        }, cancellationToken).ConfigureAwait(false);
        return RedirectTo(authorization.RedirectUri, [("code", code), ("state", authorization.State), ("iss", _endpoints.Issuer)]);
    }

    // True when the request needs a fresher sign-in than the current one (prompt=login, max_age). Once the request
    // sent the user to sign in again, a sign-in after that moment is enough: max_age counts from the request, not
    // from whenever the code is finally issued (max_age=0 could never succeed otherwise).
    private static bool IsStale(WebRequestContext request, WebOidcAuthorizationRequest authorization, DateTimeOffset now)
    {
        var authTime = request.Identity.AuthenticatedAt ?? request.Session.CreatedAt ?? now;
        if (authorization.AuthenticatedAfter is { } after)
            return authTime < after;
        return authorization.Prompt.Contains("login")
            || (authorization.MaxAge is { } maxAge && authTime < now.AddSeconds(-maxAge));
    }

    private async Task<string> SavePendingAsync(WebOidcAuthorizationRequest authorization, string? replaces, CancellationToken cancellationToken)
    {
        if (replaces is not null)
            await _store.TakePendingAsync(WebOidcCrypto.Hash(replaces), Now, cancellationToken).ConfigureAwait(false);
        var handle = WebOidcCrypto.NewHandle();
        await _store.SavePendingAsync(new WebOidcPendingAuthorization
        {
            HandleHash = WebOidcCrypto.Hash(handle),
            Request = authorization,
            ExpiresAt = Now + _options.PendingAuthorizationLifetime
        }, cancellationToken).ConfigureAwait(false);
        return handle;
    }

    private WebResult SignInRedirect(string handle, bool reauthenticate)
    {
        var login = _config.Current.Security.LoginPath;
        var returnUrl = _endpoints.Path("authorize") + "?" + PendingParameter + "=" + Uri.EscapeDataString(handle);
        return WebResult.Redirect(login + (login.Contains('?', StringComparison.Ordinal) ? "&" : "?")
            + (reauthenticate ? "reauth=1&" : "") + "returnUrl=" + Uri.EscapeDataString(returnUrl)).WithHeader("Cache-Control", "no-store");
    }

    private WebResult ErrorRedirect(WebOidcAuthorizationRequest authorization, string error, string description) =>
        ErrorRedirect(authorization.RedirectUri, authorization.State, error, description);

    private WebResult ErrorRedirect(string redirectUri, string? state, string error, string description) =>
        RedirectTo(redirectUri, [("error", error), ("error_description", description), ("state", state), ("iss", _endpoints.Issuer)]);

    private WebResult ConsentPage(WebRequestContext request, WebOidcClient client, WebOidcAuthorizationRequest authorization, WebUser user, string handle)
    {
        var scopes = authorization.Scopes.Select(s => _options.FindScope(s)).OfType<WebOidcScope>().ToList();
        if (_options.ConsentTemplate is { } template)
        {
            return WebResult.Page(template, new Dictionary<string, object?>
            {
                ["client"] = client.Name,
                ["user"] = user.UserName,
                ["scopes"] = scopes.Select(s => new Dictionary<string, object?> { ["name"] = s.Name, ["description"] = s.Description ?? s.Name }).ToList(),
                ["action"] = request.HttpContext.Request.PathBase + _endpoints.Path("authorize/consent"),
                ["request"] = handle
            }).WithHeader("Cache-Control", "no-store").WithHeader("X-Frame-Options", "DENY");
        }
        var body = new StringBuilder();
        body.Append("<h1>Allow ").Append(WebUtility.HtmlEncode(client.Name)).Append(" to use your account?</h1>")
            .Append("<p>Signed in as ").Append(WebUtility.HtmlEncode(user.UserName)).Append(".</p><p>It will be able to:</p><ul>");
        foreach (var scope in scopes)
            body.Append("<li>").Append(WebUtility.HtmlEncode(scope.Description ?? scope.Name)).Append("</li>");
        body.Append("</ul><form method=\"post\" action=\"").Append(Action(request, _endpoints.Path("authorize/consent"))).Append("\">")
            .Append(CsrfField(request))
            .Append("<input type=\"hidden\" name=\"request\" value=\"").Append(WebUtility.HtmlEncode(handle)).Append("\">")
            .Append("<button type=\"submit\" name=\"decision\" value=\"allow\">Allow</button> ")
            .Append("<button type=\"submit\" name=\"decision\" value=\"deny\">Deny</button></form>");
        return HtmlPage("Allow " + client.Name + "?", body.ToString());
    }
}
