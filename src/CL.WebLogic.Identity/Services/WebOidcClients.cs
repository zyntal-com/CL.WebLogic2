using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;

namespace CL.WebLogic.Identity.Services;

/// <summary>Finds clients through the <see cref="IWebOidcClientStore"/>, refusing invalid ones and ones of another tenant.</summary>
public sealed class WebOidcClients
{
    private readonly IWebOidcClientStore _store;
    private readonly WebIdentityProviderOptions _options;

    /// <summary>Creates the lookup.</summary>
    public WebOidcClients(IWebOidcClientStore store, WebIdentityProviderOptions options)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// The client for a request on <paramref name="requestTenantId"/> (null: no tenant), or null when there is none, it
    /// is not valid, or it belongs to another tenant.
    /// </summary>
    public async ValueTask<WebOidcClient?> FindAsync(string? clientId, string? requestTenantId, CancellationToken cancellationToken)
    {
        var client = await FindAnyAsync(clientId, cancellationToken).ConfigureAwait(false);
        return client is not null && (client.TenantId is null || string.Equals(client.TenantId, requestTenantId, StringComparison.Ordinal)) ? client : null;
    }

    /// <summary>The client whatever its tenant (for background work such as logout notices); invalid clients are still refused.</summary>
    public async ValueTask<WebOidcClient?> FindAnyAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(clientId))
            return null;
        var client = await _store.FindAsync(clientId, cancellationToken).ConfigureAwait(false);
        return client is not null && string.Equals(client.ClientId, clientId, StringComparison.Ordinal) && _options.CheckClient(client).Count == 0 ? client : null;
    }
}
