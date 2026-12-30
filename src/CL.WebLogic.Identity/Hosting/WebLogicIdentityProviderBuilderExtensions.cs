using CL.WebLogic.Hosting.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Identity.Hosting;

/// <summary>Registers the OpenID Connect provider.</summary>
public static class WebLogicIdentityProviderBuilderExtensions
{
    /// <summary>
    /// Makes the site an OpenID Connect provider for the clients in <paramref name="configure"/>. Grants and keys are
    /// kept in memory until you register an <see cref="IWebOidcGrantStore"/> and an <see cref="IWebSigningKeyStore"/>
    /// (or call <see cref="UseSigningKeyFile"/>).
    /// </summary>
    public static WebLogicBuilder AddIdentityProvider(this WebLogicBuilder builder, Action<WebIdentityProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        if (builder.Services.Any(d => d.ServiceType == typeof(WebIdentityProviderOptions)))
            throw new InvalidOperationException("AddIdentityProvider was already called.");
        var options = new WebIdentityProviderOptions();
        configure(options);
        options.Validate();

        var services = builder.Services;
        services.AddSingleton(options);
        services.TryAddSingleton<IWebOidcGrantStore, InMemoryOidcGrantStore>();
        services.TryAddSingleton<IWebSigningKeyStore, InMemorySigningKeyStore>();
        services.TryAddSingleton<IWebOidcClientStore, OptionsOidcClientStore>();
        services.AddSingleton<WebOidcClients>();
        services.AddSingleton<WebOidcEndpoints>();
        services.AddSingleton<WebSigningKeyRing>();
        services.AddSingleton<WebOidcTokenService>();
        services.AddSingleton<WebOidcConnectedApps>();
        services.AddSingleton<IWebOidcClaimsProvider, WebOidcStandardClaimsProvider>();
        services.AddSingleton<IWebAuthenticationHandler, WebOidcBearerHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<CL.WebLogic.Realtime.Services.IWebRealtimeGrantCheck, WebOidcRealtimeGrantCheck>());
        services.AddHostedService<WebIdentityProviderBackgroundService>();
        services.AddSingleton(new WebClusterContract(typeof(IWebOidcGrantStore), "codes, refresh tokens and revocations would be per node: a used code or refresh token would work again on another node"));
        services.AddSingleton(new WebClusterContract(typeof(IWebSigningKeyStore), "each node would sign with its own key, which the other nodes' JWKS does not list"));
        return builder.AddContributor<WebIdentityProviderContributor>(WebIdentityProviderContributor.Descriptor);
    }

    /// <summary>Keeps the signing keys in a JSON file (persist the data protection keys too: they encrypt the private keys).</summary>
    public static WebLogicBuilder UseSigningKeyFile(this WebLogicBuilder builder, string path)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.RemoveAll<IWebSigningKeyStore>();
        builder.Services.AddSingleton<IWebSigningKeyStore>(new FileSigningKeyStore(path));
        return builder;
    }

    /// <summary>
    /// Serves the provider's clients from your own store (apps created at run time, for example per tenant) instead of
    /// the ones registered in <c>AddIdentityProvider</c>. Clients that fail the same checks as registered ones are ignored.
    /// </summary>
    public static WebLogicBuilder UseOidcClientStore<T>(this WebLogicBuilder builder) where T : class, IWebOidcClientStore
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.RemoveAll<IWebOidcClientStore>();
        builder.Services.AddSingleton<IWebOidcClientStore, T>();
        return builder;
    }

    /// <summary>
    /// Makes every tenant its own provider: <typeparamref name="T"/> says which issuer (host) each tenant uses, so the
    /// discovery document, <c>iss</c> and token checks follow the request's host. Pair it with tenant clients
    /// (<see cref="WebOidcClient.TenantId"/>), which are accepted only on their tenant's host.
    /// </summary>
    public static WebLogicBuilder UseOidcIssuerResolver<T>(this WebLogicBuilder builder) where T : class, IWebOidcIssuerResolver
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.RemoveAll<IWebOidcIssuerResolver>();
        builder.Services.AddSingleton<IWebOidcIssuerResolver, T>();
        return builder;
    }

    /// <summary>Adds a source of user claims for ID tokens and userinfo (runs after the built-in one).</summary>
    public static WebLogicBuilder AddOidcClaimsProvider<T>(this WebLogicBuilder builder) where T : class, IWebOidcClaimsProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<IWebOidcClaimsProvider, T>();
        return builder;
    }
}
