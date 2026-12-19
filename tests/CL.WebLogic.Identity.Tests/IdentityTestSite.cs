using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Hosting;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Outbound.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Identity.Tests;

/// <summary>A site with the provider, two users, a test sign-in route and an API that echoes the bearer identity.</summary>
internal sealed partial class IdentityTestSite : IAsyncDisposable
{
    public const string Issuer = "https://site.test";
    public const string Secret = "app-secret-0123456789-0123456789-abcdef";
    public const string ApiSecret = "api-secret-0123456789-0123456789-abcdef";
    public const string RedirectUri = "https://app.test/callback";

    private IdentityTestSite(WebLogicTestHost host, ManualTimeProvider clock, RecordingSender sender)
    {
        Host = host;
        Clock = clock;
        Sender = sender;
    }

    public WebLogicTestHost Host { get; }

    public ManualTimeProvider Clock { get; }

    public RecordingSender Sender { get; }

    public static async Task<IdentityTestSite> StartAsync(Action<WebIdentityProviderOptions>? configure = null, Action<WebLogicBuilder>? configureWeb = null, string publicBaseUrl = Issuer)
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var sender = new RecordingSender();
        var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            Config = new WebLogicConfig { PublicBaseUrl = publicBaseUrl },
            ConfigureWebLogic = web =>
            {
                web.UseInMemoryAccounts();
                web.AddIdentityProvider(idp =>
                {
                    idp.AddScope("orders:read", "Read your orders");
                    idp.AddScope("payments", "Make payments", sensitive: true);
                    idp.AddClient(new WebOidcClient
                    {
                        ClientId = "app",
                        DisplayName = "The app",
                        RedirectUris = [RedirectUri],
                        PostLogoutRedirectUris = ["https://app.test/bye"],
                        AllowedScopes = ["openid", "profile", "email", "offline_access", "orders:read", "payments"],
                        GrantTypes = ["authorization_code", "refresh_token"],
                        BackChannelLogoutUri = "https://app.test/backchannel"
                    }.AddSecret(Secret));
                    idp.AddClient(new WebOidcClient
                    {
                        ClientId = "spa",
                        Type = WebOidcClientType.Public,
                        RedirectUris = ["http://127.0.0.1:5005/cb"],
                        AllowedScopes = ["openid", "profile"],
                        RequirePushedAuthorization = true,
                        RequireConsent = false
                    });
                    idp.AddClient(new WebOidcClient
                    {
                        ClientId = "worker",
                        AllowedScopes = ["orders:read", "payments"],
                        GrantTypes = ["client_credentials"]
                    }.AddSecret(ApiSecret));
                    configure?.Invoke(idp);
                });
                web.AddContributor(new DelegateContributor(b =>
                {
                    b.MapPage("/test/login/{user}", async (r, ct) =>
                    {
                        var user = await r.GetRequiredService<IWebUserStore>().FindByIdAsync(r.GetRouteValue("user")!, ct);
                        await r.Auth.SignInAsync(user!, ["pwd"], null, ct);
                        return WebResult.Text("signed in");
                    }).AllowAnonymous();
                    b.MapPage("/test/me", (r, ct) => ValueTask.FromResult<WebResult>(WebResult.Text(r.Identity.IsAuthenticated
                        ? r.Identity.Scheme + "|" + r.Identity.UserId + "|" + string.Join(' ', r.Identity.Scopes)
                        : "anonymous"))).AllowAnonymous();
                }), new WebContributorDescriptor { Id = "tests.identity", Name = "Identity tests" });
                configureWeb?.Invoke(web);
            },
            ConfigureServices = services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                services.Replace(ServiceDescriptor.Singleton<IWebOutboundSender>(sender));
            }
        });
        var users = host.Services.GetRequiredService<IWebUserStore>();
        await users.CreateAsync(new WebUser { Id = "u1", UserName = "ada", Email = "ada@example.test", EmailConfirmed = true }, CancellationToken.None);
        await users.CreateAsync(new WebUser { Id = "u2", UserName = "bob", Email = "bob@example.test", EmailConfirmed = true }, CancellationToken.None);
        return new IdentityTestSite(host, clock, sender);
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    /// <summary>A browser signed in as <paramref name="userId"/>.</summary>
    public async Task<HttpClient> BrowserAsync(string? userId = "u1")
    {
        var browser = Host.CreateClient();
        if (userId is not null)
            Assert.Equal("signed in", await browser.GetStringAsync("/test/login/" + userId));
        return browser;
    }

    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string AuthorizeUrl(string challenge, string scope = "openid profile email", string clientId = "app", string redirectUri = RedirectUri, string extra = "") =>
        "/connect/authorize?response_type=code&client_id=" + clientId + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
        + "&scope=" + Uri.EscapeDataString(scope) + "&state=st-1&nonce=n-1&code_challenge=" + challenge + "&code_challenge_method=S256" + extra;

    /// <summary>Follows the authorize request through consent and returns the redirect back to the app.</summary>
    public static async Task<Uri> AuthorizeAsync(HttpClient browser, string url, bool approve = true)
    {
        var response = await browser.GetAsync(url);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("to use your account?", html, StringComparison.Ordinal);
            response = await browser.PostAsync("/connect/authorize/consent", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__wl_csrf"] = Field(html, "__wl_csrf"),
                ["request"] = Field(html, "request"),
                ["decision"] = approve ? "allow" : "deny"
            }));
        }
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!;
    }

    public static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));

    public static string Field(string html, string name) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"" + Regex.Escape(name) + "\" value=\"([^\"]*)\"").Groups[1].Value);

    public async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(Dictionary<string, string> form, string clientId = "app", string? secret = Secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(form) };
        if (secret is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(clientId + ":" + secret)));
        var response = await Host.Client.SendAsync(request);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, JsonElement.Parse(text));
    }

    public Task<(HttpStatusCode Status, JsonElement Body)> ExchangeAsync(string code, string verifier, string clientId = "app", string? secret = Secret, string redirectUri = RedirectUri) =>
        TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier,
            ["client_id"] = clientId
        }, clientId, secret);

    /// <summary>Signs in, consents and redeems the code.</summary>
    public async Task<JsonElement> SignInAppAsync(HttpClient browser, string scope = "openid profile email")
    {
        var (verifier, challenge) = Pkce();
        var back = await AuthorizeAsync(browser, AuthorizeUrl(challenge, scope));
        var (status, body) = await ExchangeAsync(Query(back)["code"], verifier);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    /// <summary>GET with a bearer token.</summary>
    public async Task<HttpResponseMessage> GetWithTokenAsync(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await Host.Client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PostClientAsync(string path, Dictionary<string, string> form, string clientId = "app", string secret = Secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(clientId + ":" + secret)));
        return await Host.Client.SendAsync(request);
    }

    /// <summary>Records outbound messages instead of sending them.</summary>
    internal sealed class RecordingSender : IWebOutboundSender
    {
        public List<WebOutboundMessage> Messages { get; } = [];

        public bool Enqueue(WebOutboundMessage message)
        {
            lock (Messages)
                Messages.Add(message);
            return true;
        }

        public Task<bool> SendAsync(WebOutboundMessage message, CancellationToken cancellationToken) => Task.FromResult(Enqueue(message));
    }
}
