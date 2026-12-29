using CL.WebLogic.Forms.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using Samples.Hosting;
using Showcase.Forms;
using Showcase.House;
using Showcase.Layouts;
using Showcase.Looks;
using Showcase.Orders;
using Showcase.Pages;
using Showcase.Welcome;
using Showcase.Widgets;

namespace Showcase.Application;

/// <summary>Everything the showcase configures: config files, the UI kit, forms, pages and widgets.</summary>
public static class ShowcaseSetup
{
    /// <summary>Writes the settings this site relies on, unless the config file says otherwise.</summary>
    public static void WriteConfig(SamplePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        SampleConfig.WebLogic(paths)
            .Default("siteName", "Harbour")
            .Default("uiKit", "weblogic-ui")
            .Default("theme.localPath", "themes/showcase")
            .Default("realtime.clientAutoConnect", true)
            .Default("forms.partUploadFolder", paths.Folder("uploads"))
            // Nobody signs in here and nothing is kept in a session, so the in-memory stores are fine in Production too.
            .Default("security.allowDevelopmentStores", true)
            .Save();
        foreach (var (library, section) in new[] { ("CL.Storage", "storage"), ("CL.GitHelper", "githelper"), ("CL.NetUtils", "netutils") })
            SampleConfig.DisableUnlessConfigured(paths, library, section);
    }

    /// <summary>Registers the site with WebLogic.</summary>
    public static void ConfigureWebLogic(WebLogicBuilder web, SamplePaths paths)
    {
        ArgumentNullException.ThrowIfNull(web);
        ArgumentNullException.ThrowIfNull(paths);

        web.StopCodeLogicOnShutdown();
        web.Services.AddSingleton(services => new ShopStore(Path.Combine(paths.Folder("shop"), "shop.json"), services.GetRequiredService<TimeProvider>()));
        web.Services.AddSingleton<OrderDesk>();
        web.Services.AddSingleton(_ => new JsonFile<HouseState>(Path.Combine(paths.Folder("shop"), "house.json"), () => new HouseState()));
        web.Services.AddSingleton(_ => new JsonFile<LayoutState>(Path.Combine(paths.Folder("shop"), "layouts.json"), () => new LayoutState()));
        web.Services.AddSingleton<ShopNames>();
        web.Services.AddSingleton<CallTimes>();
        web.AddBookings();
        web.Services.AddSingleton<SmartHouse>();
        web.Services.AddSingleton<HouseSimulation>();
        web.Services.AddHostedService(services => services.GetRequiredService<HouseSimulation>());

        web.AddUiKit("ui-kits/weblogic-ui.uikit.json");
        web.AddTemplateGlobals<VisitorLookGlobals>();

        web.AddForm<OrderForm>()
           .AddForm<ShopForm>()
           .AddForm<WelcomeForm>()
           .AddFormValidator<OrderForm, OrderFormValidator>()
           .AddFormOptions("customers", [.. ShopSeed.Customers.Select(name => new WebFieldOption(name, name))]);

        AddContributor<OverviewPages>(web, "showcase.overview", "Overview");
        AddContributor<OrderPages>(web, "showcase.orders", "Orders");
        AddContributor<HousePages>(web, "showcase.house", "Smart home");
        AddContributor<ArrangePages>(web, "showcase.arrange", "Arranging a page");
        AddContributor<WelcomePages>(web, "showcase.welcome", "Welcome guide");
        AddContributor<ShopDataPages>(web, "showcase.data", "Charts and menus");
        AddContributor<SettingsPages>(web, "showcase.settings", "Settings");
        AddContributor<LookPages>(web, "showcase.look", "Themes and components");
        AddContributor<ShopWidgets>(web, "showcase.widgets", "Widgets");
    }

    private static void AddContributor<T>(WebLogicBuilder web, string id, string name) where T : class, IWebContributor
    {
        web.Services.AddSingleton<T>();
        web.AddContributor<T>(new WebContributorDescriptor { Id = id, Name = name, Kind = "Application" });
    }
}
