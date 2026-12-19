using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Cms.Hosting;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Outbound.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Seo.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Cms.Tests;

/// <summary>A site with pages and a blog, an editor, and recorders for webhooks, IndexNow and CDN purges.</summary>
internal sealed class CmsTestSite : IAsyncDisposable
{
    public const string WebhookSecret = "hook-secret-0123456789-0123456789-abcdef";

    private CmsTestSite(WebLogicTestHost host, Recorder recorder)
    {
        Host = host;
        Recorded = recorder;
    }

    public WebLogicTestHost Host { get; }

    public Recorder Recorded { get; }

    public static async Task<CmsTestSite> StartAsync(Action<WebLogicBuilder>? configure = null)
    {
        var recorder = new Recorder();
        var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            Config = new WebLogicConfig { PublicBaseUrl = "https://site.test" },
            ConfigureWebLogic = web =>
            {
                web.UseInMemoryAccounts();
                web.AddSitemap();
                web.AddOutputCachePolicy("cms-pages", p => p.Expire(TimeSpan.FromHours(1)));
                web.AddCms(cms => cms
                    .AddType(new WebCmsType { Name = "page", Template = "templates/cms/page", OutputCachePolicy = "cms-pages" })
                    .AddType(new WebCmsType { Name = "post", PathPrefix = "/blog", Template = "templates/cms/page", ListTemplate = "templates/cms/list" })
                    .AddWebhook("https://hooks.test/cms", WebhookSecret, "published", "slug-changed"));
                configure?.Invoke(web);
                web.AddContributor(new DelegateContributor(b =>
                {
                    b.MapPage("/test/login/{user}", async (r, ct) =>
                    {
                        var user = await r.GetRequiredService<IWebUserStore>().FindByIdAsync(r.GetRouteValue("user")!, ct);
                        await r.Auth.SignInAsync(user!, ["pwd"], null, ct);
                        return WebResult.Text("signed in");
                    }).AllowAnonymous();
                    b.MapPage("/test/csrf", (r, ct) => ValueTask.FromResult<WebResult>(WebResult.Text(r.GetRequiredService<CL.WebLogic.Security.Antiforgery.IWebCsrfTokens>().GetToken(r.HttpContext)))).AllowAnonymous();
                }), new WebContributorDescriptor { Id = "tests.cms", Name = "CMS tests" });
            },
            ConfigureServices = services =>
            {
                services.AddSingleton(recorder);
                services.Replace(ServiceDescriptor.Singleton<IWebOutboundSender>(recorder));
                services.Replace(ServiceDescriptor.Singleton<IWebIndexNow>(recorder));
                services.AddSingleton<IWebCdnPurger>(recorder);
            }
        });
        host.WriteContentFile("theme/templates/cms/page.html",
            "<h1>{model:entry.title}</h1>{if:model:preview}<p class=\"preview\">PREVIEW r{model:entry.revision}</p>{/if}<div class=\"body\">{model:entry.body}</div><p>{model:entry.fields.mood}</p>");
        host.WriteContentFile("theme/templates/cms/list.html",
            "<ul>{foreach:model:entries as e}<li><a href=\"{e:url}\">{e:title}</a></li>{/foreach}</ul>");
        var users = host.Services.GetRequiredService<IWebUserStore>();
        await users.CreateAsync(new WebUser { Id = "editor", UserName = "ed", Email = "ed@example.test", EmailConfirmed = true, Permissions = ["cms.edit", "cms.publish"] }, CancellationToken.None);
        await users.CreateAsync(new WebUser { Id = "writer", UserName = "wr", Email = "wr@example.test", EmailConfirmed = true, Permissions = ["cms.edit"] }, CancellationToken.None);
        return new CmsTestSite(host, recorder);
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    /// <summary>A signed-in browser that sends the CSRF header with every request.</summary>
    public async Task<HttpClient> EditorAsync(string user = "editor")
    {
        var client = Host.CreateClient();
        Assert.Equal("signed in", await client.GetStringAsync("/test/login/" + user));
        client.DefaultRequestHeaders.Add("X-CSRF-Token", await client.GetStringAsync("/test/csrf"));
        return client;
    }

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonElement.Parse(text);
    }

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) => client.PostAsJsonAsync(path, body);

    /// <summary>Records webhooks, IndexNow submissions and CDN purges.</summary>
    internal sealed class Recorder : IWebOutboundSender, IWebIndexNow, IWebCdnPurger
    {
        public List<WebOutboundMessage> Webhooks { get; } = [];
        public List<string> IndexNow { get; } = [];
        public List<string> Purged { get; } = [];

        public bool Enqueue(WebOutboundMessage message)
        {
            lock (Webhooks)
                Webhooks.Add(message);
            return true;
        }

        public Task<bool> SendAsync(WebOutboundMessage message, CancellationToken cancellationToken) => Task.FromResult(Enqueue(message));

        public void Submit(IEnumerable<string> pathsOrUrls)
        {
            lock (IndexNow)
                IndexNow.AddRange(pathsOrUrls);
        }

        public ValueTask PurgeTagsAsync(IReadOnlyList<string> tags, CancellationToken cancellationToken)
        {
            lock (Purged)
                Purged.AddRange(tags);
            return ValueTask.CompletedTask;
        }
    }
}
