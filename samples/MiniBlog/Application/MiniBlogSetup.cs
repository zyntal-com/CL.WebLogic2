using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Cms.Data.Hosting;
using CL.WebLogic.Cms.Hosting;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Identity.Hosting;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Seo.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Data.Hosting;
using CL.WebLogic.Data.Models;
using CL.WebLogic.Routing.Models;
using MiniBlog.Configuration;
using MiniBlog.Data;
using MiniBlog.Data.Posts;
using MiniBlog.Data.Stores;
using MiniBlog.Forms;
using MiniBlog.Pages;
using Samples.Hosting;

namespace MiniBlog.Application;

/// <summary>Config files from the environment, database stores, forms and the public pages.</summary>
public static class MiniBlogSetup
{
    /// <summary>
    /// Writes the environment into the config files: the WebLogic/mail variables every sample reads,
    /// plus <c>MINIBLOG_MYSQL_HOST</c>, <c>_PORT</c>, <c>_DATABASE</c>, <c>_USERNAME</c>, <c>_PASSWORD</c>.
    /// </summary>
    public static void WriteConfig(SamplePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        SampleConfig.WebLogic(paths)
            .Default("siteName", "Northwind Journal")
            .Default("uiKit", "plain")
            .Remove("forms.renderer").Remove("client.uiAdapter") // before 5.2; still in the files of existing volumes
            .Save();
        SampleConfig.Mail(paths).Save();
        var host = DemoEnvironment.Text("MINIBLOG_MYSQL_HOST");
        ConfigFilePatch.Open(paths.LibraryConfig("CL.Data", "data"))
            .Default("connections.Default.provider", "mysql")
            .Default("connections.Default.syncMode", "developer")
            .Set("connections.Default.host", host)
            .Set("connections.Default.port", DemoEnvironment.Number("MINIBLOG_MYSQL_PORT"))
            .Set("connections.Default.database", DemoEnvironment.Text("MINIBLOG_MYSQL_DATABASE"))
            .Set("connections.Default.username", DemoEnvironment.Text("MINIBLOG_MYSQL_USERNAME"))
            .Set("connections.Default.password", DemoEnvironment.Text("MINIBLOG_MYSQL_PASSWORD"))
            // MySQL 8 hands out its RSA key for caching_sha2_password over the private network.
            .Set("connections.Default.mySql.allowPublicKeyRetrieval", host is null ? null : true)
            .Save();
        foreach (var (library, section) in new[] { ("CL.Storage", "storage"), ("CL.GitHelper", "githelper"), ("CL.NetUtils", "netutils") })
            SampleConfig.DisableUnlessConfigured(paths, library, section);
    }

    private static readonly string[] SitemapExcludes = ["/login", "/forgot-password", "/account/**", "/admin/**"];

    /// <summary>The demo OpenID Connect client (<c>MINIBLOG_OIDC_CLIENT_SECRET</c> turns it on).</summary>
    public const string DemoClientId = "demo-app";

    /// <summary>Registers the blog's stores, forms, pages, CMS, sitemap and identity provider.</summary>
    public static void ConfigureWebLogic(WebLogicBuilder web, MiniBlogConfig config, SamplePaths paths)
    {
        ArgumentNullException.ThrowIfNull(web);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(paths);

        web.StopCodeLogicOnShutdown();
        web.Services.AddSingleton(config);
        web.Services.AddSingleton(new BlogDatabase(config.ConnectionName));
        web.Services.AddSingleton<DocumentStore>();
        web.Services.AddSingleton<BlogPostService>();

        // Every WebLogic store in the database (CodeLogic.WebLogic.Data), so several instances can share
        // it. The blog has no API, so API keys stay switched off.
        web.UseDataStores(config.ConnectionName, o => o.Stores = WebDataStores.All & ~WebDataStores.ApiKeys)
           .UseApiKeyStore<NullWebApiKeyStore>();
        // After UseDataStores: hosted services start in order, and the seeder needs the wl_* tables.
        web.Services.AddHostedService<BlogSeeder>();
        if (SampleConfig.HasSmtp)
            web.UseMailNotifications();
        else
            web.UseOutboxNotifications();

        web.AddOutputCachePolicy(BlogCache.Policy, p => p.Tag(BlogCache.Tag).Expire(TimeSpan.FromMinutes(30)));
        web.AddForm<LoginForm>()
           .AddForm<ForgotPasswordForm>()
           .AddForm<ResetPasswordForm>();

        web.Services.AddSingleton<BlogPages>();
        web.AddContributor<BlogPages>(new WebContributorDescriptor { Id = "miniblog.pages", Name = "Blog", Kind = "Application" });
        web.Services.AddSingleton<AccountPages>();
        web.AddContributor<AccountPages>(new WebContributorDescriptor { Id = "miniblog.account", Name = "Sign-in", Kind = "Application" });

        AddContent(web, config);
        AddIdentityProvider(web, paths);
    }

    // CMS pages (in MySQL), the sitemap (posts and pages; an index beyond MINIBLOG_SITEMAP_MAX_ENTRIES), robots.txt, llms.txt.
    private static void AddContent(WebLogicBuilder web, MiniBlogConfig config)
    {
        web.AddCms(cms => cms.AddType(new WebCmsType
        {
            Name = "page",
            PathPrefix = "/pages",
            Template = "templates/cms/page",
            ListTemplate = "templates/cms/pages",
            OutputCachePolicy = BlogCache.Policy
        }));
        web.UseCmsDataStore(config.ConnectionName);

        web.AddSitemap(s =>
        {
            s.MaxEntries = DemoEnvironment.Number("MINIBLOG_SITEMAP_MAX_ENTRIES") ?? WebSitemapOptions.ProtocolMaxEntries;
            foreach (var path in SitemapExcludes)
                s.ExcludePaths.Add(path);
        });
        web.AddSitemapProvider<BlogSitemapProvider>();
        web.AddLlmsTxt(o => o.Summary = "A small blog about building web sites with CodeLogic WebLogic.");
    }

    // The site is also an OpenID Connect provider: apps can sign in with the blog's accounts and edit its
    // pages through the CMS API with the cms:write scope.
    private static void AddIdentityProvider(WebLogicBuilder web, SamplePaths paths)
    {
        var secret = DemoEnvironment.Text("MINIBLOG_OIDC_CLIENT_SECRET");
        web.AddIdentityProvider(idp =>
        {
            idp.AddScope("cms:write", "Edit the site's pages");
            if (secret is not null)
            {
                idp.AddClient(new WebOidcClient
                {
                    ClientId = DemoClientId,
                    DisplayName = "Demo app",
                    RedirectUris = [DemoEnvironment.Text("MINIBLOG_OIDC_REDIRECT_URI") ?? "http://127.0.0.1:5099/callback"],
                    AllowedScopes = ["openid", "profile", "email", "offline_access", "cms:write"],
                    GrantTypes = ["authorization_code", "refresh_token"]
                }.AddSecret(secret));
            }
        });
        web.UseSigningKeyFile(Path.Combine(paths.Folder("oidc"), "signing-keys.json"));
    }
}
