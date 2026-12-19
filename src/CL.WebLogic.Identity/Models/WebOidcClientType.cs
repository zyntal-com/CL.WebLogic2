namespace CL.WebLogic.Identity.Models;

/// <summary>Whether a client can keep a secret.</summary>
public enum WebOidcClientType
{
    /// <summary>A server-side app with a client secret.</summary>
    Confidential,

    /// <summary>A browser or native app: no secret, PKCE only, refresh tokens always rotated.</summary>
    Public
}
