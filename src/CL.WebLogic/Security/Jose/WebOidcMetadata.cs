using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;

namespace CL.WebLogic.Security.Jose;

/// <summary>
/// Discovery documents and signing keys of OpenID Connect issuers, cached for a day. An ID token
/// signed with an unknown key id refreshes the key set (at most every 30 seconds per issuer), so
/// issuers can rotate keys without a restart and forged key ids cannot cause a fetch storm.
/// </summary>
public sealed class WebOidcMetadata
{
    /// <summary>
    /// Name of the <see cref="HttpClient"/> that fetches discovery documents and key sets (10-second
    /// timeout); configure a proxy or handler with <c>services.AddHttpClient(HttpClientName)</c>.
    /// </summary>
    public const string HttpClientName = "weblogic-oidc";

    private static readonly TimeSpan CacheTime = TimeSpan.FromHours(24);
    private static readonly TimeSpan MinRefresh = TimeSpan.FromSeconds(30);
    private const long MaxDocumentBytes = 512 * 1024;

    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, (WebOidcConfiguration Value, DateTimeOffset Until)> _configurations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (IReadOnlyList<WebJsonWebKey> Keys, DateTimeOffset LoadedAt)> _keys = new(StringComparer.Ordinal);
    // When each key set was last fetched (or tried): the refresh cooldown counts from the start of a fetch.
    private readonly ConcurrentDictionary<string, DateTimeOffset> _fetchedAt = new(StringComparer.Ordinal);
    // The fetch in flight per key set: concurrent callers share it instead of each fetching.
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<WebJsonWebKey>>>> _fetches = new(StringComparer.Ordinal);

    /// <summary>Creates the cache.</summary>
    public WebOidcMetadata(IHttpClientFactory http, TimeProvider? time = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The discovery document of <paramref name="authority"/> (its <c>issuer</c> must match).</summary>
    public async Task<WebOidcConfiguration> GetConfigurationAsync(string authority, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (_configurations.TryGetValue(authority, out var cached) && cached.Until > now)
            return cached.Value;

        using var document = await GetJsonAsync(authority.TrimEnd('/') + "/.well-known/openid-configuration", cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var configuration = new WebOidcConfiguration(
            Required(root, "issuer"), Required(root, "authorization_endpoint"), Required(root, "token_endpoint"),
            Optional(root, "userinfo_endpoint"), Required(root, "jwks_uri"));
        // OpenID Connect Discovery 1.0 §4.3: the issuer must be the authority the document came from.
        // A multi-tenant template ("…/{tenantid}/v2.0") must still be on the authority's own origin.
        if (configuration.Issuer.TrimEnd('/') != authority.TrimEnd('/') && !IsTenantTemplateOf(configuration.Issuer, authority))
            throw new InvalidOperationException($"Discovery for '{authority}' names a different issuer ('{configuration.Issuer}').");
        foreach (var url in new[] { configuration.AuthorizationEndpoint, configuration.TokenEndpoint, configuration.JwksUri })
            RequireHttps(url);
        _configurations[authority] = (configuration, now + CacheTime);
        return configuration;
    }

    /// <summary>
    /// The signing keys at <paramref name="jwksUri"/>; <paramref name="refresh"/> reloads them unless a fetch started
    /// moments ago (successful or not). Concurrent callers share one fetch per key set.
    /// </summary>
    public async Task<IReadOnlyList<WebJsonWebKey>> GetKeysAsync(string jwksUri, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(jwksUri);
        var now = _time.GetUtcNow();
        if (_keys.TryGetValue(jwksUri, out var cached))
        {
            if (!refresh && now - cached.LoadedAt < CacheTime)
                return cached.Keys;
            if (refresh && _fetchedAt.TryGetValue(jwksUri, out var fetchedAt) && now - fetchedAt < MinRefresh)
                return cached.Keys;
        }

        Lazy<Task<IReadOnlyList<WebJsonWebKey>>>? fetch = null;
        fetch = new Lazy<Task<IReadOnlyList<WebJsonWebKey>>>(() => FetchKeysAsync(jwksUri, fetch!));
        var shared = _fetches.GetOrAdd(jwksUri, fetch);
        // One caller giving up does not cancel the others' fetch (the HTTP client's timeout bounds it).
        return await shared.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<WebJsonWebKey>> FetchKeysAsync(string jwksUri, Lazy<Task<IReadOnlyList<WebJsonWebKey>>> self)
    {
        _fetchedAt[jwksUri] = _time.GetUtcNow();
        try
        {
            using var document = await GetJsonAsync(jwksUri, CancellationToken.None).ConfigureAwait(false);
            var keys = document.RootElement.TryGetProperty("keys", out var array) && array.ValueKind == JsonValueKind.Array
                ? (IReadOnlyList<WebJsonWebKey>)[.. array.EnumerateArray().Select(WebJsonWebKey.FromJson).OfType<WebJsonWebKey>()]
                : [];
            _keys[jwksUri] = (keys, _time.GetUtcNow());
            return keys;
        }
        finally
        {
            _fetches.TryRemove(new KeyValuePair<string, Lazy<Task<IReadOnlyList<WebJsonWebKey>>>>(jwksUri, self));
        }
    }

    /// <summary>Throws when <paramref name="url"/> is not an absolute <c>https</c> URL.</summary>
    public static void RequireHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"'{url}' is not an absolute https URL.");
    }

    private static bool IsTenantTemplateOf(string issuer, string authority) =>
        issuer.Contains("{tenantid}", StringComparison.Ordinal)
        && Uri.TryCreate(issuer.Replace("{tenantid}", "tenant", StringComparison.Ordinal), UriKind.Absolute, out var template)
        && Uri.TryCreate(authority, UriKind.Absolute, out var origin)
        && string.Equals(template.GetLeftPart(UriPartial.Authority), origin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        RequireHttps(url);
        using var response = await _http.CreateClient(HttpClientName).GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxDocumentBytes)
            throw new InvalidOperationException($"'{url}' returned a document that is too large.");
        await response.Content.LoadIntoBufferAsync(MaxDocumentBytes, cancellationToken).ConfigureAwait(false); // chunked answers have no length
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static string Required(JsonElement root, string name) =>
        Optional(root, name) ?? throw new InvalidOperationException($"The discovery document has no '{name}'.");

    private static string? Optional(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
