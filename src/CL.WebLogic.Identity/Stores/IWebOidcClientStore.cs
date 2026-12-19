using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Stores;

/// <summary>
/// Where the provider finds its clients. The default serves the clients registered with
/// <see cref="WebIdentityProviderOptions.AddClient"/>; register your own (<c>UseOidcClientStore</c>) when apps are
/// created at run time, for example one set per tenant. A client with a <see cref="WebOidcClient.TenantId"/> is
/// only accepted on that tenant's host, whatever the store returns.
/// </summary>
public interface IWebOidcClientStore
{
    /// <summary>The client with <paramref name="clientId"/>, or null when there is none.</summary>
    ValueTask<WebOidcClient?> FindAsync(string clientId, CancellationToken cancellationToken);
}
