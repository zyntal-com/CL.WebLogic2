using System.Net;

namespace CL.WebLogic.Identity.Models;

/// <summary>
/// Settings of the OpenID Connect provider (<c>web.AddIdentityProvider</c>). The issuer is the site's
/// <c>PublicBaseUrl</c>, which must be set.
/// </summary>
public sealed class WebIdentityProviderOptions
{
    /// <summary>The grant types the provider knows.</summary>
    public static IReadOnlyList<string> KnownGrantTypes { get; } = ["authorization_code", "refresh_token", "client_credentials"];

    /// <summary>Path of the protocol endpoints (<c>/connect/authorize</c>, <c>/connect/token</c>…).</summary>
    public string PathPrefix { get; set; } = "/connect";

    /// <summary>Default access token lifetime.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>ID token lifetime.</summary>
    public TimeSpan IdTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Authorization code lifetime.</summary>
    public TimeSpan AuthorizationCodeLifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Lifetime of a pushed authorization request.</summary>
    public TimeSpan PushedRequestLifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long an authorization may wait for the user to sign in and consent.</summary>
    public TimeSpan PendingAuthorizationLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The longest a grant with refresh tokens lives, however often it is refreshed.</summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>How long one refresh token stays usable without being used.</summary>
    public TimeSpan RefreshTokenIdleLifetime { get; set; } = TimeSpan.FromDays(14);

    /// <summary>
    /// A retry of the same refresh (same client, same token) within this window gets the same new tokens back;
    /// any other reuse of a used refresh token revokes the whole grant.
    /// </summary>
    public TimeSpan RefreshRetryWindow { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>How long a signing key is used before the next one takes over.</summary>
    public TimeSpan KeyRotationInterval { get; set; } = TimeSpan.FromDays(90);

    /// <summary>How long a new signing key is published before it signs, so clients' key caches pick it up.</summary>
    public TimeSpan KeyPublishAhead { get; set; } = TimeSpan.FromDays(2);

    /// <summary>The <c>aud</c> of JWT access tokens; null for the issuer.</summary>
    public string? AccessTokenAudience { get; set; }

    /// <summary>Theme template for the consent page; null for the built-in page.</summary>
    public string? ConsentTemplate { get; set; }

    /// <summary>Theme template for the sign-out confirmation and signed-out pages; null for the built-in pages.</summary>
    public string? LogoutTemplate { get; set; }

    /// <summary>CORS policy (<c>web.AddCorsPolicy</c>) applied to the endpoints browser apps call; null for none.</summary>
    public string? CorsPolicy { get; set; }

    /// <summary>The registered clients.</summary>
    public IList<WebOidcClient> Clients { get; } = [];

    /// <summary>The scopes clients may ask for (the OpenID ones are there from the start).</summary>
    public IList<WebOidcScope> Scopes { get; } =
    [
        new() { Name = "openid", Description = "Sign you in" },
        new() { Name = "profile", Description = "See your name", Claims = ["name", "preferred_username"] },
        new() { Name = "email", Description = "See your e-mail address", Claims = ["email", "email_verified"] },
        new() { Name = "offline_access", Description = "Stay connected when you are not using it" }
    ];

    /// <summary>Adds a client.</summary>
    public WebIdentityProviderOptions AddClient(WebOidcClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        Clients.Add(client);
        return this;
    }

    /// <summary>Adds a scope (an API permission).</summary>
    public WebIdentityProviderOptions AddScope(string name, string? description = null, bool sensitive = false)
    {
        Scopes.Add(new WebOidcScope { Name = name, Description = description, Sensitive = sensitive });
        return this;
    }

    /// <summary>The client with <paramref name="clientId"/>, or null.</summary>
    public WebOidcClient? FindClient(string? clientId) =>
        string.IsNullOrEmpty(clientId) ? null : Clients.FirstOrDefault(c => string.Equals(c.ClientId, clientId, StringComparison.Ordinal));

    /// <summary>The scope named <paramref name="name"/>, or null.</summary>
    public WebOidcScope? FindScope(string name) => Scopes.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    /// <summary>The longest any token signed by the provider stays valid (keys are kept that long after retiring).</summary>
    public TimeSpan LongestSignedTokenLifetime =>
        new[] { AccessTokenLifetime, IdTokenLifetime, TimeSpan.FromMinutes(2) }
            .Concat(Clients.Select(c => c.AccessTokenLifetime ?? TimeSpan.Zero)).Max();

    /// <summary>Throws when the settings or a client are not usable.</summary>
    public void Validate()
    {
        var errors = new List<string>();
        if (!PathPrefix.StartsWith('/') || PathPrefix.EndsWith('/') || PathPrefix.Contains("//", StringComparison.Ordinal))
            errors.Add("PathPrefix must be a path like /connect");
        foreach (var (name, value, max) in new[]
        {
            ("AccessTokenLifetime", AccessTokenLifetime, TimeSpan.FromDays(1)), ("IdTokenLifetime", IdTokenLifetime, TimeSpan.FromDays(1)),
            ("AuthorizationCodeLifetime", AuthorizationCodeLifetime, TimeSpan.FromMinutes(10)), ("PushedRequestLifetime", PushedRequestLifetime, TimeSpan.FromMinutes(10)),
            ("PendingAuthorizationLifetime", PendingAuthorizationLifetime, TimeSpan.FromHours(1)), ("RefreshTokenLifetime", RefreshTokenLifetime, TimeSpan.FromDays(400)),
            ("RefreshTokenIdleLifetime", RefreshTokenIdleLifetime, TimeSpan.FromDays(400)), ("RefreshRetryWindow", RefreshRetryWindow, TimeSpan.FromSeconds(30)),
            ("KeyRotationInterval", KeyRotationInterval, TimeSpan.FromDays(3650))
        })
        {
            if (value <= TimeSpan.Zero || value > max)
                errors.Add($"{name} must be above zero and at most {max}");
        }
        if (KeyPublishAhead < TimeSpan.Zero || KeyPublishAhead >= KeyRotationInterval)
            errors.Add("KeyPublishAhead must be at least zero and shorter than KeyRotationInterval");

        foreach (var duplicate in Scopes.GroupBy(s => s.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"Scope '{duplicate.Key}' is declared twice");
        foreach (var scope in Scopes.Where(s => string.IsNullOrWhiteSpace(s.Name) || s.Name.Any(c => c <= ' ' || c == '"' || c == '\\' || c > '~')))
            errors.Add($"Scope '{scope.Name}' has a character scopes cannot contain");
        foreach (var duplicate in Clients.GroupBy(c => c.ClientId, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"Client '{duplicate.Key}' is registered twice");
        foreach (var client in Clients)
            ValidateClient(client, errors);

        if (errors.Count > 0)
            throw new InvalidOperationException("The identity provider settings are not valid: " + string.Join("; ", errors) + ".");
    }

    /// <summary>The problems with <paramref name="client"/> (empty when it is valid); for clients that come from a store at run time.</summary>
    public IReadOnlyList<string> CheckClient(WebOidcClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        var errors = new List<string>();
        ValidateClient(client, errors);
        return errors;
    }

    private void ValidateClient(WebOidcClient client, List<string> errors)
    {
        var id = client.ClientId;
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Any(c => c < ' ' || c > '~' || c == ':'))
            errors.Add($"Client id '{id}' must be 1-200 printable characters without ':'");
        foreach (var grant in client.GrantTypes.Where(g => !KnownGrantTypes.Contains(g, StringComparer.Ordinal)))
            errors.Add($"Client '{id}': unknown grant type '{grant}'");
        if (client.Type == WebOidcClientType.Confidential && client.SecretHashes.Count == 0)
            errors.Add($"Client '{id}' is confidential but has no secret");
        if (client.Type == WebOidcClientType.Public && client.SecretHashes.Count > 0)
            errors.Add($"Client '{id}' is public and must not have a secret");
        if (client.Type == WebOidcClientType.Public && client.GrantTypes.Contains("client_credentials", StringComparer.Ordinal))
            errors.Add($"Client '{id}' is public and cannot use client credentials");
        if (client.GrantTypes.Contains("authorization_code", StringComparer.Ordinal) && client.RedirectUris.Count == 0)
            errors.Add($"Client '{id}' uses authorization codes but has no redirect URI");
        foreach (var uri in client.RedirectUris.Where(u => !IsRedirectUri(u)))
            errors.Add($"Client '{id}': redirect URI '{uri}' must be an absolute https URL (or http on a loopback address) without fragment");
        foreach (var uri in client.PostLogoutRedirectUris.Where(u => !IsRedirectUri(u)))
            errors.Add($"Client '{id}': post-logout redirect URI '{uri}' must be an absolute https URL (or http on a loopback address) without fragment");
        if (client.BackChannelLogoutUri is { } logout && (!Uri.TryCreate(logout, UriKind.Absolute, out var logoutUri) || logoutUri.Scheme != Uri.UriSchemeHttps || logoutUri.Fragment.Length > 0))
            errors.Add($"Client '{id}': the back-channel logout URI must be an https URL without fragment");
        foreach (var scope in client.AllowedScopes.Where(s => FindScope(s) is null))
            errors.Add($"Client '{id}': scope '{scope}' is not declared (options.AddScope)");
        if (client.AccessTokenLifetime is { } lifetime && (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromDays(1)))
            errors.Add($"Client '{id}': AccessTokenLifetime must be above zero and at most a day");
    }

    /// <summary>True for an absolute https URL, or http on a loopback address, without fragment or user info.</summary>
    public static bool IsRedirectUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) ? IPAddress.IsLoopback(ip) : uri.Host == "localhost")));
}
