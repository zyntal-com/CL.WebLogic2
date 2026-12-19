namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Chooses the issuer for a tenant, so each tenant host is its own OpenID Connect provider (own discovery
/// document, own <c>iss</c>). Without one, the issuer is <c>PublicBaseUrl</c> for everybody.
/// </summary>
public interface IWebOidcIssuerResolver
{
    /// <summary>The issuer URL (https, no query or fragment, no trailing slash needed) for the tenant, or null to use <c>PublicBaseUrl</c>.</summary>
    string? IssuerFor(string? tenantId);
}
