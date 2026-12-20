using System.Security.Cryptography;
using System.Text;
using System.Buffers.Text;

namespace CL.WebLogic.Identity.Models;

/// <summary>An app allowed to sign users in through the provider (or to call APIs as itself).</summary>
public sealed class WebOidcClient
{
    /// <summary>The <c>client_id</c>.</summary>
    public required string ClientId { get; init; }

    /// <summary>
    /// The tenant this client belongs to; it is accepted only on that tenant's host (the request's tenant must match).
    /// Null for a client of the whole site.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>The name shown on the consent and sign-out pages.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Confidential (has a secret) or public (browser or native app).</summary>
    public WebOidcClientType Type { get; init; } = WebOidcClientType.Confidential;

    /// <summary>SHA-256 hashes of the accepted secrets (several while one is being replaced); see <see cref="AddSecret"/>.</summary>
    public IList<string> SecretHashes { get; init; } = [];

    /// <summary>Exact redirect URIs (https, or http on a loopback address for native apps).</summary>
    public IList<string> RedirectUris { get; init; } = [];

    /// <summary>Exact URIs the user may be sent back to after signing out.</summary>
    public IList<string> PostLogoutRedirectUris { get; init; } = [];

    /// <summary>The scopes the client may ask for.</summary>
    public IList<string> AllowedScopes { get; init; } = ["openid", "profile", "email"];

    /// <summary>The grant types it may use: <c>authorization_code</c>, <c>refresh_token</c>, <c>client_credentials</c>.</summary>
    public IList<string> GrantTypes { get; init; } = ["authorization_code"];

    /// <summary>Authorization requests must come through the pushed authorization endpoint (PAR).</summary>
    public bool RequirePushedAuthorization { get; init; }

    /// <summary>
    /// The user approves the scopes once on a consent page. Turn it off only for the site's own apps; the user
    /// cannot tell them apart from the site.
    /// </summary>
    public bool RequireConsent { get; init; } = true;

    /// <summary>The access token format (sensitive scopes always get opaque tokens).</summary>
    public WebAccessTokenFormat AccessTokenFormat { get; init; } = WebAccessTokenFormat.Jwt;

    /// <summary>Access token lifetime for this client; null for the provider default.</summary>
    public TimeSpan? AccessTokenLifetime { get; init; }

    /// <summary>Where logout tokens are POSTed when the user signs out (https, public address).</summary>
    public string? BackChannelLogoutUri { get; init; }

    /// <summary>Logout tokens carry the <c>sid</c> of the ended sign-in.</summary>
    public bool BackChannelLogoutSessionRequired { get; init; } = true;

    /// <summary>
    /// The client may introspect access tokens issued to other clients (a resource server checking the tokens it is
    /// sent). Off by default: a confidential client introspects only its own tokens, and gets <c>{"active":false}</c>
    /// for anyone else's (RFC 7662 section 4).
    /// </summary>
    public bool MayIntrospectAnyToken { get; init; }

    /// <summary>Adds an accepted secret (at least 32 characters); only its hash is kept.</summary>
    public WebOidcClient AddSecret(string secret)
    {
        SecretHashes.Add(HashSecret(secret));
        return this;
    }

    /// <summary>The stored form of a client secret, for <see cref="SecretHashes"/> from configuration.</summary>
    public static string HashSecret(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.Length < 32)
            throw new ArgumentException("Client secrets must be at least 32 characters (use RandomNumberGenerator).", nameof(secret));
        return Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    /// <summary>True when <paramref name="secret"/> is one of the client's secrets (constant time).</summary>
    public bool CheckSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length > 512)
            return false;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        var match = false;
        Span<byte> bytes = stackalloc byte[SHA256.HashSizeInBytes];
        foreach (var stored in SecretHashes)
        {
            // A malformed configured hash never matches (it used to throw: a 500 on the token endpoint).
            match |= Base64Url.IsValid(stored, out var length) && length == bytes.Length
                && Base64Url.TryDecodeFromChars(stored, bytes, out _) && CryptographicOperations.FixedTimeEquals(bytes, hash);
        }
        return match;
    }

    /// <summary>The name to show for the client.</summary>
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? ClientId : DisplayName;
}
