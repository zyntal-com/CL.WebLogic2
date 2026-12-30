using CL.WebLogic.Auth.External;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Hosting;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using Samples.Hosting;
using Showcase.Accounts;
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
    private static readonly string[] AdminGroups = ["admins"];

    private static readonly string[] SignInSteps =
    [
        "/account/two-factor", "/account/recovery-code", "/account/passkeys/sign-in", "/account/passkeys/two-factor",
        "/account/external", "/account/practice-provider"
    ];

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
            // The accounts are the made-up ones of a Development run (nobody exists elsewhere), so in-memory stores are fine.
            .Default("security.allowDevelopmentStores", true)
            .Default("security.loginPath", "/account/login")
            .Default("auth.twoFactor.issuer", "Harbour")
            // Admins get through maintenance mode; the steps of signing in stay open so they can get in.
            .Default("maintenance.allowGroups", AdminGroups)
            .Default("maintenance.allowPaths", SignInSteps)
            .Save();
        foreach (var (library, section) in new[] { ("CL.Storage", "storage"), ("CL.GitHelper", "githelper"), ("CL.NetUtils", "netutils") })
            SampleConfig.DisableUnlessConfigured(paths, library, section);
    }

    /// <summary>Registers the site with WebLogic.</summary>
    public static void ConfigureWebLogic(WebLogicBuilder web, SamplePaths paths, bool development)
    {
        ArgumentNullException.ThrowIfNull(web);
        ArgumentNullException.ThrowIfNull(paths);

        web.StopCodeLogicOnShutdown();
        web.Services.AddSingleton(services => new ShopStore(Path.Combine(paths.Folder("shop"), "shop.json"), services.GetRequiredService<TimeProvider>()));
        web.Services.AddSingleton<OrderDesk>();
        web.Services.AddSingleton(_ => new JsonFile<HouseState>(Path.Combine(paths.Folder("shop"), "house.json"), () => new HouseState()));
        web.Services.AddSingleton(_ => new JsonFile<LayoutState>(Path.Combine(paths.Folder("shop"), "layouts.json"), () => new LayoutState()));
        web.Services.AddSingleton(_ => new JsonFile<DeskState>(Path.Combine(paths.Folder("shop"), "desk.json"), () => new DeskState()));
        web.Services.AddSingleton<ShopNames>();
        web.Services.AddSingleton<CallTimes>();
        web.AddBookings();
        web.Services.AddSingleton<SmartHouse>();
        web.Services.AddSingleton<HouseSimulation>();
        web.Services.AddHostedService(services => services.GetRequiredService<HouseSimulation>());

        web.AddUiKit("ui-kits/weblogic-ui.uikit.json");
        AddAccounts(web, development);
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
        AddContributor<DeskPages>(web, "showcase.desk", "Desk");
        AddContributor<WelcomePages>(web, "showcase.welcome", "Welcome guide");
        AddContributor<ShopDataPages>(web, "showcase.data", "Charts and menus");
        AddContributor<SettingsPages>(web, "showcase.settings", "Settings");
        AddContributor<LookPages>(web, "showcase.look", "Themes and components");
        AddContributor<ShopWidgets>(web, "showcase.widgets", "Widgets");
    }

    /// <summary>Sign-in, the account pages and connected apps. Made-up people and services exist in Development only.</summary>
    private static void AddAccounts(WebLogicBuilder web, bool development)
    {
        web.UseInMemoryAccounts();
        AddContributor<SignInPages>(web, "showcase.signin", "Sign in");
        AddContributor<SecurityPages>(web, "showcase.security", "Your account");
        AddContributor<ConnectedPages>(web, "showcase.connected", "Connected apps");
        if (!development)
            return;

        web.Services.AddHostedService<DemoAccounts>();
        web.Services.AddSingleton<PracticeProvider>();
        web.Services.AddSingleton<IWebExternalLoginProvider>(services => services.GetRequiredService<PracticeProvider>());
        AddContributor<PracticeProviderPages>(web, "showcase.practice", "Practice provider");

        // The issuer is PublicBaseUrl (DEMO_PUBLIC_URL, set by launchSettings.json).
        if (Environment.GetEnvironmentVariable("DEMO_PUBLIC_URL") is { Length: > 0 } publicUrl)
        {
            web.AddIdentityProvider(provider => provider.AddClient(new WebOidcClient
            {
                ClientId = ConnectedPages.PlannerId,
                DisplayName = "Delivery planner",
                Type = WebOidcClientType.Public,
                RedirectUris = [publicUrl.TrimEnd('/') + "/account/apps"]
            }));
        }
    }

    private static void AddContributor<T>(WebLogicBuilder web, string id, string name) where T : class, IWebContributor
    {
        web.Services.AddSingleton<T>();
        web.AddContributor<T>(new WebContributorDescriptor { Id = id, Name = name, Kind = "Application" });
    }
}
