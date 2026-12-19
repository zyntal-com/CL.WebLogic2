using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Stores;

/// <summary>The default client store: the clients from <see cref="WebIdentityProviderOptions"/>.</summary>
public sealed class OptionsOidcClientStore : IWebOidcClientStore
{
    private readonly WebIdentityProviderOptions _options;

    /// <summary>Creates the store.</summary>
    public OptionsOidcClientStore(WebIdentityProviderOptions options) => _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc/>
    public ValueTask<WebOidcClient?> FindAsync(string clientId, CancellationToken cancellationToken) => ValueTask.FromResult(_options.FindClient(clientId));
}
