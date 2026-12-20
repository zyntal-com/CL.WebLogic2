using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Models;
using CL.WebLogic.Security.Services;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Cross-origin access: CORS policies for other applications and the site's own origins.</summary>
public static class WebLogicCorsBuilderExtensions
{
    /// <summary>
    /// Adds a named CORS policy for <c>.WithCors(name)</c>, in one place: the ASP.NET policy is
    /// registered, and when it allows credentials the origins it lists are trusted by the CSRF check
    /// <b>on the routes that use it only</b> (the CSRF token is still required). Such a policy must list
    /// its origins (https, or http on localhost) and gets the CSRF header added to its allowed headers.
    /// </summary>
    /// <exception cref="InvalidOperationException">The policy is unsafe or the name is taken.</exception>
    public static WebLogicBuilder AddCorsPolicy(this WebLogicBuilder builder, string name, Action<CorsPolicyBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(configure);
        if (builder.Services.Any(d => d.ServiceType == typeof(CorsPolicyName) && ((CorsPolicyName)d.ImplementationInstance!).Name == name))
            throw new InvalidOperationException($"A CORS policy named '{name}' is already registered.");
        builder.Services.AddSingleton(new CorsPolicyName(name));

        Check(name, Build(configure)); // fail at startup, not on the first cross-origin request
        builder.Services.AddOptions<CorsOptions>().Configure<WebLogicConfigHolder>((options, config) =>
        {
            var policy = Build(configure);
            if (policy.SupportsCredentials && !policy.AllowAnyHeader)
            {
                // The CSRF header name is read when the options are first built (a change needs a restart).
                var header = config.Current.Security.Csrf.HeaderName;
                if (!policy.Headers.Contains(header, StringComparer.OrdinalIgnoreCase))
                    policy.Headers.Add(header);
            }
            options.AddPolicy(name, policy);
        });
        return builder;
    }

    /// <summary>Replaces how the site's own origins are decided (for example per tenant).</summary>
    public static WebLogicBuilder UseSiteOrigins<TOrigins>(this WebLogicBuilder builder) where TOrigins : class, IWebSiteOrigins
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IWebSiteOrigins, TOrigins>());
        return builder;
    }

    private static CorsPolicy Build(Action<CorsPolicyBuilder> configure)
    {
        var policy = new CorsPolicyBuilder();
        configure(policy);
        return policy.Build(); // ASP.NET refuses AllowAnyOrigin together with AllowCredentials
    }

    private static void Check(string name, CorsPolicy policy)
    {
        if (!policy.SupportsCredentials)
            return;
        if (policy.Origins.Count == 0)
            throw new InvalidOperationException($"CORS policy '{name}' allows credentials, so it must list its origins (WithOrigins).");
        // WithOrigins(...) plus a permissive SetIsOriginAllowed predicate would allow every origin.
        if (policy.IsOriginAllowed("https://weblogic-origin-check.invalid"))
            throw new InvalidOperationException($"CORS policy '{name}' allows credentials for any origin (SetIsOriginAllowed): list the origins instead.");
        foreach (var origin in policy.Origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || WebSecuritySettings.NormalizeOrigin(origin).Length == 0
                || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
                throw new InvalidOperationException($"CORS policy '{name}' allows credentials for '{origin}': use an https origin (http only for localhost).");
        }
    }

    private sealed record CorsPolicyName(string Name);
}
