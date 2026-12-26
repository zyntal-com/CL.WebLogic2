using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Content.Services;
using CL.WebLogic.Diagnostics.Services;
using CL.WebLogic.Localization.Services;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Headers;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Theming.Services;
using CL.WebLogic.UiKits.Services;
using CodeLogic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Registers WebLogic with an ASP.NET Core host.</summary>
public static class WebLogicServiceCollectionExtensions
{
    /// <summary>
    /// Adds WebLogic using the loaded <see cref="WebLogicLibrary"/>. Load and start CodeLogic
    /// (with <c>WebLogicLibrary</c>) before the host is built.
    /// </summary>
    public static WebLogicBuilder AddCodeLogicWebLogic(this IHostApplicationBuilder builder, Action<WebLogicBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Services.AddCodeLogicWebLogic(configure);
    }

    /// <summary>Adds WebLogic using the loaded <see cref="WebLogicLibrary"/>.</summary>
    public static WebLogicBuilder AddCodeLogicWebLogic(this IServiceCollection services, Action<WebLogicBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IWebLogicContext>(_ => ResolveLibraryContext());
        services.TryAddSingleton<IWebPluginSource, CodeLogicPluginSource>();
        services.TryAddSingleton<IWebLibraryResolver, CodeLogicLibraryResolver>();
        return AddCore(services, configure);
    }

    /// <summary>
    /// Adds WebLogic over an explicit <see cref="IWebLogicContext"/> — used by tests and by hosts
    /// that run WebLogic without the static CodeLogic runtime. No plugins are discovered.
    /// </summary>
    public static WebLogicBuilder AddCodeLogicWebLogic(this IServiceCollection services, IWebLogicContext context, Action<WebLogicBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);
        services.TryAddSingleton(context);
        services.TryAddSingleton<IWebPluginSource, EmptyPluginSource>();
        services.TryAddSingleton<IWebLibraryResolver, EmptyLibraryResolver>();
        return AddCore(services, configure);
    }

    private static WebLogicBuilder AddCore(IServiceCollection services, Action<WebLogicBuilder>? configure)
    {
        services.TryAddSingleton<WebLogicConfigHolder>(sp => sp.GetRequiredService<IWebLogicContext>().Config);

        // Routing
        services.TryAddSingleton<WebRouteRegistry>();
        services.TryAddSingleton<ContributorRegistrar>();
        services.TryAddSingleton<WebLogicEndpointDataSource>();

        // Hosting
        services.TryAddSingleton<DefaultErrorPageRenderer>();
        services.TryAddSingleton<IWebErrorPageRenderer, ThemedErrorPageRenderer>();
        services.AddHostedService(sp => sp.GetRequiredService<ThemeSyncService>());
        services.AddHostedService<ContributorBootstrapper>();
        services.AddHostedService<PluginContributionWatcher>();
        services.AddHostedService<WebUiKitGuard>(); // after the plugins have added theirs
        services.AddHealthChecks().AddCheck<WebLogicHealthCheck>("weblogic", tags: ["ready"]);
        services.AddCors();

        // Diagnostics: metrics and spans cost a flag check until a listener (OpenTelemetry) attaches.
        services.AddMetrics();
        services.TryAddSingleton<WebLogicMetrics>();
        services.AddHostedService<WebLogicMetricsRecorder>();

        // UI kits
        services.TryAddSingleton<WebUiKitRegistry>();

        // Theming
        services.TryAddSingleton<WebThemeRoot>();
        services.TryAddSingleton<IWebThemeRoot>(sp => sp.GetRequiredService<WebThemeRoot>());
        services.TryAddSingleton(sp => new WebThemeChain(sp.GetRequiredService<WebLogicConfigHolder>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<WebThemePreview>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebThemeSelector, WebThemePreview>(sp => sp.GetRequiredService<WebThemePreview>()));
        services.TryAddSingleton<WebActiveTheme>();
        services.TryAddSingleton<ThemePreviewContributor>();
        services.TryAddSingleton<Performance.Services.WebPerformanceHeaders>();
        services.TryAddSingleton<Outbound.Services.WebOutboundSender>();
        services.TryAddSingleton<Outbound.Services.IWebOutboundSender>(sp => sp.GetRequiredService<Outbound.Services.WebOutboundSender>());
        services.AddHostedService(sp => sp.GetRequiredService<Outbound.Services.WebOutboundSender>());
        services.AddHttpClient(Outbound.Services.WebOutboundSender.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(Outbound.Services.WebOutboundSender.CreateGuardedHandler);
        services.TryAddSingleton<Seo.Services.WebMarkdownRoutes>();
        services.TryAddSingleton<Performance.Services.WebPerformanceContributor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebThemeSource, LocalThemeSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebThemeSource, GitThemeSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebThemeSource, StorageThemeSource>());
        services.TryAddSingleton(sp => new ThemeSyncService(sp.GetServices<IWebThemeSource>(), sp.GetRequiredService<IWebThemeRoot>(),
            sp.GetRequiredService<WebLogicConfigHolder>(), sp.GetRequiredService<ThemeTemplateLoader>(), sp.GetRequiredService<IWebLogicContext>(), ThemeCaches(sp)));
        services.TryAddSingleton(sp => new ThemeAssetResolver(sp.GetRequiredService<WebActiveTheme>(), sp.GetRequiredService<WebLogicConfigHolder>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ThemeAssetContributor>();
        services.TryAddSingleton<PluginAssetContributor>();
        services.TryAddSingleton<WebContributedAssets>();

        WebLogicSecurityRegistration.AddSecurity(services);
        WebLogicAuthRegistration.AddAuth(services);
        WebLogicFormsRegistration.AddForms(services);
        WebLogicFeaturesRegistration.AddFeatures(services);
        AddTemplates(services);

        var builder = new WebLogicBuilder(services);
        configure?.Invoke(builder);
        return builder;
    }

    // Everything a theme sync must drop: the built-in caches (or their replacements, when they are theme caches too)
    // and any app cache registered as IWebThemeCache.
    private static IEnumerable<IWebThemeCache> ThemeCaches(IServiceProvider sp) =>
        new object?[] { sp.GetService<WebThemeChain>(), sp.GetService<ThemeAssetResolver>(), sp.GetService<ITemplateAssetUrlResolver>(), sp.GetService<IWebTextResources>() }
            .OfType<IWebThemeCache>().Concat(sp.GetServices<IWebThemeCache>());

    private static void AddTemplates(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<TemplateInterpreter>();
        services.TryAddSingleton<ClosureTemplateCompiler>();
        services.TryAddSingleton<WebContributedTemplates>();
        services.TryAddSingleton(sp => new ThemeTemplateLoader(sp.GetRequiredService<WebActiveTheme>(), sp.GetRequiredService<WebLogicConfigHolder>(),
            sp.GetRequiredService<TemplateInterpreter>(), sp.GetRequiredService<ClosureTemplateCompiler>(), sp.GetService<TimeProvider>(),
            sp.GetService<WebContributedTemplates>(), sp.GetServices<IWebCompiledTemplateProvider>(),
            sp.GetRequiredService<IWebLogicContext>()));
        services.TryAddSingleton<ITemplateLoader>(sp => sp.GetRequiredService<ThemeTemplateLoader>());
        services.TryAddSingleton<TemplateFilterRegistry>();
        services.TryAddSingleton<Client.Services.ClientAssetCatalog>(_ => new Client.Services.ClientAssetCatalog());
        services.TryAddSingleton<Runtime.Services.WebFlash>();
        services.TryAddSingleton<Client.Services.ClientScriptProvider>();
        services.TryAddSingleton<Client.Services.ClientContributor>();
        services.TryAddSingleton<ITemplateScriptProvider>(sp => sp.GetRequiredService<Client.Services.ClientScriptProvider>());
        services.TryAddSingleton<ITemplateAssetUrlResolver, ThemeAssetUrlResolver>();
        services.TryAddSingleton<IWebTextResources>(sp => new ThemeJsonTextResources(sp.GetRequiredService<WebActiveTheme>(), sp.GetRequiredService<WebLogicConfigHolder>(),
            sp.GetRequiredService<IWebLogicContext>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<IWebTextLocalizer, WebResourceTextLocalizer>();
        services.TryAddSingleton<WebCultureResolver>();
        services.TryAddSingleton<WebCultureCookie>();
        services.TryAddSingleton<LocalizationContributor>();
        services.TryAddSingleton<ICspNonceProvider, CspNonceProvider>();
        services.TryAddSingleton<IWebMarkdownRenderer>(_ => new WebMarkdownRenderer());
        services.TryAddSingleton<IWebHtmlSanitizer>(_ => new WebHtmlSanitizer());
        services.TryAddSingleton<TemplateRenderServices>();
        services.TryAddSingleton<IWebTemplateRenderer, WebTemplateRenderer>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITemplateGlobalsProvider, ConfigTemplateGlobalsProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITemplateGlobalsProvider, CultureTemplateGlobalsProvider>());
        services.TryAddSingleton<WebThemeSettings>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITemplateGlobalsProvider, ThemeSettingsGlobalsProvider>());
    }

    private static IWebLogicContext ResolveLibraryContext() =>
        Libraries.Get<WebLogicLibrary>()?.Context
        ?? throw new InvalidOperationException(
            "CL.WebLogic is not running. Load it with 'await Libraries.LoadAsync<WebLogicLibrary>()' and call " +
            "'await CodeLogic.ConfigureAsync()' / 'await CodeLogic.StartAsync()' before building the web host.");
}
