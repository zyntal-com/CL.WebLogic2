using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Security.Jose;

/// <summary>Registers the shared <see cref="WebOidcMetadata"/> cache and its HTTP client.</summary>
public static class WebOidcServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="WebOidcMetadata"/> and the named client <see cref="WebOidcMetadata.HttpClientName"/>
    /// (10-second timeout). Safe to call more than once.
    /// </summary>
    public static IServiceCollection AddWebOidcMetadata(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ServiceType == typeof(WebOidcMetadata)))
            return services;
        services.AddHttpClient(WebOidcMetadata.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
        services.TryAddSingleton<WebOidcMetadata>();
        return services;
    }
}
