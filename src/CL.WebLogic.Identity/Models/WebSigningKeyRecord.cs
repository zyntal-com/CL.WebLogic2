namespace CL.WebLogic.Identity.Models;

/// <summary>A stored ES256 signing key; the private key is encrypted with ASP.NET data protection.</summary>
public sealed record WebSigningKeyRecord
{
    /// <summary>The <c>kid</c>.</summary>
    public required string KeyId { get; init; }

    /// <summary>The PKCS#8 private key, data-protected and base64url-encoded.</summary>
    public required string ProtectedPrivateKey { get; init; }

    /// <summary>The public key as a JWK (JSON).</summary>
    public required string PublicJwk { get; init; }

    /// <summary>When it was made (and published in the JWKS).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it starts signing.</summary>
    public required DateTimeOffset ActivatesAt { get; init; }

    /// <summary>When a newer key took over; it stays published until tokens it signed have expired.</summary>
    public DateTimeOffset? RetiredAt { get; init; }
}
