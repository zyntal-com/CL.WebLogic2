namespace CL.WebLogic.Auth.Accounts;

/// <summary>The default <see cref="IWebAccountLinkBase"/>: every tenant uses <c>PublicBaseUrl</c>.</summary>
public sealed class WebPublicBaseLinkBase : IWebAccountLinkBase
{
    /// <inheritdoc/>
    public string? BaseUrlFor(string? tenantId) => null;
}
