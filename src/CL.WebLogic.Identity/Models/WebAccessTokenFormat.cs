namespace CL.WebLogic.Identity.Models;

/// <summary>What an access token looks like.</summary>
public enum WebAccessTokenFormat
{
    /// <summary>A signed <c>at+jwt</c> (RFC 9068) that APIs check without calling the provider.</summary>
    Jwt,

    /// <summary>A random reference that only the provider can resolve (introspection), revoked at once.</summary>
    Opaque
}
