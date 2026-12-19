namespace CL.WebLogic.Auth.Accounts;

/// <summary>
/// Chooses the site address that account e-mails (verification, password reset, e-mail change, magic link) link to.
/// A multi-tenant site where every tenant has its own host returns that host here; <c>PublicBaseUrl</c> is used when this
/// returns null or something that is not a plain <c>http(s)</c> origin. The address must come from the app's own tenant data,
/// never from the request's Host header.
/// </summary>
public interface IWebAccountLinkBase
{
    /// <summary>The base address (for example <c>https://acme.example.com</c>) for a user of <paramref name="tenantId"/>, or null for <c>PublicBaseUrl</c>.</summary>
    string? BaseUrlFor(string? tenantId);
}
