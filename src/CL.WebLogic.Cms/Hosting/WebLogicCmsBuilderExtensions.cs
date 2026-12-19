using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Services;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Hosting.Models;
using CL.WebLogic.Hosting.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Cms.Hosting;

/// <summary>Registers the CMS.</summary>
public static class WebLogicCmsBuilderExtensions
{
    /// <summary>
    /// Adds the CMS with the types in <paramref name="configure"/>. Content is kept in memory until an
    /// <see cref="IWebCmsStore"/> is registered (<c>CodeLogic.WebLogic.Cms.Data</c>). Published entries are listed in
    /// the sitemap when <c>web.AddSitemap()</c> is on.
    /// </summary>
    public static WebLogicBuilder AddCms(this WebLogicBuilder builder, Action<WebCmsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        if (builder.Services.Any(d => d.ServiceType == typeof(WebCmsOptions)))
            throw new InvalidOperationException("AddCms was already called.");
        var options = new WebCmsOptions();
        configure(options);
        options.Validate();

        var services = builder.Services;
        services.AddSingleton(options);
        services.TryAddSingleton<IWebCmsStore, InMemoryCmsStore>();
        services.TryAddSingleton<IWebCmsEntryAccess, WebCmsOpenAccess>();
        services.AddSingleton<WebCmsPublisher>();
        services.AddSingleton<WebCmsService>();
        services.AddSingleton(new WebClusterContract(typeof(IWebCmsStore), "content edited on one node would not exist on the others"));
        builder.AddSitemapProvider<WebCmsSitemapProvider>();
        return builder.AddContributor<WebCmsContributor>(WebCmsContributor.Descriptor);
    }

    /// <summary>
    /// Replaces who may read published entries (see <see cref="IWebCmsEntryAccess"/>). Call after <see cref="AddCms"/>.
    /// </summary>
    public static WebLogicBuilder UseCmsEntryAccess<TAccess>(this WebLogicBuilder builder) where TAccess : class, IWebCmsEntryAccess
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IWebCmsEntryAccess, TAccess>());
        return builder;
    }
}
