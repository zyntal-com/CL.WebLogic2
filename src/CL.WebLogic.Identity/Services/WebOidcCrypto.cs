using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace CL.WebLogic.Identity.Services;

/// <summary>Random handles and the hashes they are stored under.</summary>
internal static class WebOidcCrypto
{
    public const string AccessTokenPrefix = "wlat_";
    public const string RefreshTokenPrefix = "wlrt_";

    public static string NewHandle(string prefix = "") => prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string NewId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    public static string Hash(string value) => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>The <c>at_hash</c> of an access token: the left half of its SHA-256.</summary>
    public static string LeftHalfHash(string value) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(value)).AsSpan(0, 16));

    /// <summary>True when <paramref name="verifier"/> is a valid PKCE verifier whose S256 is <paramref name="challenge"/>.</summary>
    public static bool CheckPkce(string? verifier, string challenge)
    {
        if (verifier is null || verifier.Length is < 43 or > 128 || !verifier.All(IsUnreserved))
            return false;
        var computed = Encoding.ASCII.GetBytes(Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
        return CryptographicOperations.FixedTimeEquals(computed, Encoding.ASCII.GetBytes(challenge));
    }

    /// <summary>True for a base64url S256 challenge (43 characters).</summary>
    public static bool IsChallenge(string? value) => value is { Length: 43 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// The <c>sid</c> of a sign-in: stable while the session is renewed, different for every sign-in. Not a secret
    /// (relying parties see it), and nothing can be done with it alone.
    /// </summary>
    public static string SessionId(string issuer, string userId, DateTimeOffset sessionCreatedAt) =>
        Hash(issuer + "\n" + userId + "\n" + sessionCreatedAt.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture))[..22];

    private static bool IsUnreserved(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~';
}
