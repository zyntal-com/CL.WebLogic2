using System.Net;
using System.Text.Json;
using CL.WebLogic.Auth.Handlers;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.IntegrationTests.Auth;

public sealed class JwtBearerTests : IDisposable
{
    private static readonly string[] StaffGroup = ["staff"];

    private const string Audience = "https://api.site.test";
    private readonly WebTestTokenIssuer _issuer = new();
    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private Task<WebLogicTestHost> StartAsync(Func<WebJwtBearerOptions, WebJwtBearerOptions>? change = null)
    {
        var options = new WebJwtBearerOptions { Authority = _issuer.Issuer, Audience = Audience };
        return AuthTestSite.StartAsync(web: w => w.AddJwtBearer(change?.Invoke(options) ?? options), options: new WebLogicTestHostOptions
        {
            ConfigureServices = services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
                services.AddHttpClient(WebOidcMetadata.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _issuer).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
            }
        });
    }

    private static async Task<HttpResponseMessage> MeAsync(WebLogicTestHost host, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        return await host.Client.SendAsync(request);
    }

    [Fact]
    public async Task A_valid_access_token_signs_the_caller_in_with_its_scopes_and_groups()
    {
        await using var host = await StartAsync();
        var token = _issuer.CreateToken("user-7", Audience, new { scope = "orders:read orders:write", groups = StaffGroup });

        var response = await MeAsync(host, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("user-7", me.GetProperty("user").GetString());
        Assert.Equal("bearer", me.GetProperty("scheme").GetString());
        Assert.Equal("orders:read,orders:write", me.GetProperty("scopes").GetString());
        Assert.Equal("staff", me.GetProperty("groups").GetString());
    }

    [Fact]
    public async Task Id_tokens_other_audiences_expired_and_foreign_tokens_are_refused()
    {
        await using var host = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, _issuer.CreateToken("u", Audience, type: "JWT"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, _issuer.CreateToken("u", "https://other.test"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, _issuer.CreateToken("u", Audience, now: DateTimeOffset.UtcNow.AddHours(-1)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, "not-a-jwt")).StatusCode);

        using var stranger = new WebTestTokenIssuer();
        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, stranger.CreateToken("u", Audience))).StatusCode);
    }

    [Fact]
    public async Task Issuers_that_type_access_tokens_as_JWT_can_be_allowed()
    {
        await using var host = await StartAsync(o => o with { AllowedTypes = ["at+jwt", "JWT"] });
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(host, _issuer.CreateToken("u", Audience, type: "JWT"))).StatusCode);
    }

    [Fact]
    public async Task A_rotated_key_is_fetched_once_and_unknown_key_ids_do_not_cause_a_fetch_storm()
    {
        await using var host = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(host, _issuer.CreateToken("u", Audience, now: _clock.GetUtcNow()))).StatusCode);
        Assert.Equal(1, _issuer.JwksRequests);

        _issuer.KeyId = "test-key-2"; // the issuer rotates (same key material, new id)
        _clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(host, _issuer.CreateToken("u", Audience, now: _clock.GetUtcNow()))).StatusCode);
        Assert.Equal(2, _issuer.JwksRequests);

        _issuer.KeyId = "forged";
        var forged = _issuer.CreateToken("u", Audience, now: _clock.GetUtcNow());
        _issuer.KeyId = "test-key-2";
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(host, forged)).StatusCode);
        Assert.Equal(2, _issuer.JwksRequests); // refreshes are limited to one per 30 seconds
    }

    [Fact]
    public async Task Regression_A_realtime_connection_ends_when_its_token_expires() // security audit M7
    {
        await using var host = await StartAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + _issuer.CreateToken("user-7", Audience, now: _clock.GetUtcNow()));
        await using var stream = await Realtime.SseStream.OpenAsync(client, "/_weblogic/realtime/sse");
        var hub = host.Services.GetRequiredService<CL.WebLogic.Realtime.Services.WebRealtimeHub>();
        Assert.Equal(_clock.GetUtcNow().AddMinutes(10).ToUnixTimeSeconds(), hub.Connections.Single().Identity.ExpiresAt!.Value.ToUnixTimeSeconds());

        _clock.Advance(TimeSpan.FromMinutes(11)); // before realtime.maxConnectionMinutes (60)

        Assert.Null(await stream.NextAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, hub.ConnectionCount);
    }

    [Fact]
    public void Options_are_checked_at_startup()
    {
        Assert.Throws<InvalidOperationException>(() => new WebJwtBearerOptions { Authority = "http://idp.test", Audience = Audience }.Validate());
        Assert.Throws<InvalidOperationException>(() => new WebJwtBearerOptions { Authority = _issuer.Issuer, Audience = " " }.Validate());
    }

    public void Dispose() => _issuer.Dispose();
}
