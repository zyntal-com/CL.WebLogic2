using System.Globalization;
using CL.WebLogic.Client.Services;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Localization.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Tests.Client;

public sealed class ClientScriptProviderTests
{
    [Fact]
    public void The_constructor_without_a_localizer_is_still_there() => // assemblies built against it call exactly this one
        Assert.NotNull(typeof(ClientScriptProvider).GetConstructor([typeof(ClientAssetCatalog), typeof(WebLogicConfigHolder), typeof(IHostEnvironment),
            typeof(WebFlash), typeof(WebUiKitRegistry), typeof(ITemplateAssetUrlResolver)]));

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void ConfigJson_is_reused_until_the_configuration_is_swapped()
    {
        var holder = new WebLogicConfigHolder(new WebLogicConfig());
        var provider = new ClientScriptProvider(new ClientAssetCatalog(), holder, new Env());

        var first = provider.ConfigJson("", true, "layouts/main");
        Assert.Same(first, provider.ConfigJson("", true, "layouts/main"));
        Assert.NotEqual(first, provider.ConfigJson("/app", true, "layouts/main"));
        Assert.NotEqual(first, provider.ConfigJson("", false, "layouts/main"));

        var next = new WebLogicConfig();
        next.Security.Csrf.HeaderName = "X-Other-Csrf";
        holder.Swap(next);

        var swapped = provider.ConfigJson("", true, "layouts/main");
        Assert.NotEqual(first, swapped);
        Assert.Contains("X-Other-Csrf", swapped, StringComparison.Ordinal);
    }

    private sealed class Texts : IWebTextLocalizer
    {
        public Dictionary<string, string> Values { get; } = [];

        public string GetText(string key, CultureInfo? culture = null) => Values.GetValueOrDefault(key, key);
    }

    [Fact]
    public void ConfigJson_carries_the_localized_failure_texts_and_follows_changes()
    {
        var texts = new Texts();
        var provider = new ClientScriptProvider(new ClientAssetCatalog(), new WebLogicConfigHolder(new WebLogicConfig()), new Env(), localizer: texts);

        var english = provider.ConfigJson("", true, null);
        Assert.Contains("\"texts\":null", english, StringComparison.Ordinal);

        texts.Values["client.saveFailed"] = "Ikke gemt";
        var danish = provider.ConfigJson("", true, null);
        Assert.Contains("\"texts\":{\"saveFailed\":\"Ikke gemt\"}", danish, StringComparison.Ordinal);
        Assert.Same(danish, provider.ConfigJson("", true, null));
        Assert.Contains("Ikke gemt", provider.ConfigJson("", true, null, new WebFlashMessage("Saved", "success")), StringComparison.Ordinal);

        texts.Values.Clear();
        Assert.Equal(english, provider.ConfigJson("", true, null));
    }

    [Fact]
    public void ConfigJson_with_a_flash_message_is_never_cached()
    {
        var provider = new ClientScriptProvider(new ClientAssetCatalog(), new WebLogicConfigHolder(new WebLogicConfig()), new Env());

        var plain = provider.ConfigJson("", true, null);
        var flashed = provider.ConfigJson("", true, null, new WebFlashMessage("Saved", "success"));

        Assert.Contains("Saved", flashed, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved", provider.ConfigJson("", true, null), StringComparison.Ordinal);
        Assert.Same(plain, provider.ConfigJson("", true, null));
    }
}
