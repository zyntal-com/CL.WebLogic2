using CL.WebLogic.Seo.Models;
using CL.WebLogic.Seo.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Sitemap, robots.txt, llms.txt and crawler registration on <see cref="WebLogicBuilder"/> (off unless called).</summary>
public static class WebLogicSeoBuilderExtensions
{
    /// <summary>
    /// Serves <c>/sitemap.xml</c> (anonymous GET page routes without parameters, plus the entries of every
    /// <see cref="IWebSitemapProvider"/>; a sitemap index of <c>/sitemap-{n}.xml</c> files when there are more than
    /// <c>MaxEntries</c>), <c>/robots.txt</c>, the optional HTML sitemap and IndexNow (<see cref="IWebIndexNow"/>). URLs
    /// are absolute from <c>PublicBaseUrl</c>; without it the sitemap answers 404. Calling it again only applies
    /// <paramref name="configure"/> again.
    /// </summary>
    public static WebLogicBuilder AddSitemap(this WebLogicBuilder builder, Action<WebSitemapOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var existing = builder.Services.FirstOrDefault(d => d.ServiceType == typeof(WebSitemapOptions))?.ImplementationInstance as WebSitemapOptions;
        var options = existing ?? new WebSitemapOptions();
        configure?.Invoke(options);
        options.EnsureValid();
        if (existing is not null)
            return builder;

        builder.Services.AddSingleton(options);
        builder.Services.TryAddSingleton<WebSitemapService>();
        builder.Services.TryAddSingleton<WebIndexNowService>();
        builder.Services.TryAddSingleton<IWebIndexNow>(sp => sp.GetRequiredService<WebIndexNowService>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WebIndexNowService>());
        builder.Services.AddHttpClient(WebIndexNowService.HttpClientName);
        return builder.AddContributor<SitemapContributor>(SitemapContributor.Descriptor);
    }

    /// <summary>
    /// Serves <c>/llms.txt</c>: the site's title, summary and details for AI agents, the sitemap's pages (with
    /// <see cref="AddSitemap"/>; pages with <c>WithMarkdown()</c> link to their <c>.md</c> version) and extra sections.
    /// </summary>
    public static WebLogicBuilder AddLlmsTxt(this WebLogicBuilder builder, Action<WebLlmsTxtOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var existing = builder.Services.FirstOrDefault(d => d.ServiceType == typeof(WebLlmsTxtOptions))?.ImplementationInstance as WebLlmsTxtOptions;
        var options = existing ?? new WebLlmsTxtOptions();
        configure?.Invoke(options);
        if (options.CacheSeconds < 0)
            throw new InvalidOperationException("WebLlmsTxtOptions.CacheSeconds must not be negative.");
        if (options.MaxPages < 1)
            throw new InvalidOperationException("WebLlmsTxtOptions.MaxPages must be at least 1.");
        if (existing is not null)
            return builder;
        builder.Services.AddSingleton(options);
        builder.Services.TryAddSingleton<WebLlmsTxtContributor>();
        return builder.AddContributor<WebLlmsTxtContributor>(WebLlmsTxtContributor.Descriptor);
    }

    /// <summary>Adds a verifier of signed crawler requests (RFC 9421, <see cref="Bots.Services.IWebBotSignatureVerifier"/>).</summary>
    public static WebLogicBuilder AddBotSignatureVerifier<TVerifier>(this WebLogicBuilder builder) where TVerifier : class, Bots.Services.IWebBotSignatureVerifier
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<Bots.Services.IWebBotSignatureVerifier, TVerifier>());
        return builder;
    }

    /// <summary>Adds a source of dynamic sitemap entries (posts, products, …); several are listed in registration order. Use with <see cref="AddSitemap"/>.</summary>
    public static WebLogicBuilder AddSitemapProvider<TProvider>(this WebLogicBuilder builder) where TProvider : class, IWebSitemapProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebSitemapProvider, TProvider>());
        return builder;
    }

    /// <summary>Makes <typeparamref name="TProvider"/> the only source of dynamic sitemap entries (removes the ones added before).</summary>
    public static WebLogicBuilder UseSitemapProvider<TProvider>(this WebLogicBuilder builder) where TProvider : class, IWebSitemapProvider
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.RemoveAll<IWebSitemapProvider>();
        builder.Services.AddSingleton<IWebSitemapProvider, TProvider>();
        return builder;
    }
}
