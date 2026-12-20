using System.Net;
using System.Security.Cryptography;
using System.Text;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Webhooks;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.IntegrationTests.Security;

/// <summary>Security audit L9: the body readers used a fixed 1 MiB instead of <c>security.limits.maxBodyBytes</c>.</summary>
public sealed class BodyLimitTests
{
    private const string Secret = "whsec_limit";

    public sealed class Payload
    {
        public string? S { get; set; }
    }

    private static Task<WebLogicTestHost> StartAsync(long maxBodyBytes)
    {
        var config = new WebLogicConfig();
        config.Security.Limits.MaxBodyBytes = maxBodyBytes;
        return WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            Config = config,
            ConfigureWebLogic = web => web.AddContributor(new DelegateContributor(b =>
            {
                b.MapApi("/text", async (r, ct) => WebResult.Text("len=" + (await r.ReadBodyAsStringAsync(ct)).Length), "POST").AllowAnonymous().AllowCrossSitePost();
                b.MapApi("/json", async (r, ct) => WebResult.Text("len=" + (await r.ReadJsonAsync<Payload>(ct))!.S!.Length), "POST").AllowAnonymous().AllowCrossSitePost();
                b.MapApi("/bind", async (r, ct) =>
                {
                    var bound = await r.BindJsonAsync<Payload>(ct);
                    return bound.IsValid ? WebResult.Text("len=" + bound.Model!.S!.Length) : WebResult.Status(400);
                }, "POST").AllowAnonymous().AllowCrossSitePost();
                b.MapApi("/hook", async (r, ct) =>
                {
                    var verified = await r.GetRequiredService<WebWebhookVerifier>().VerifyAsync(r, new WebWebhookOptions
                    {
                        Secrets = [Secret],
                        SignatureHeader = "X-Signature",
                        MaxBodyBytes = 8 * 1024 * 1024
                    }, ct);
                    return verified.IsFailure ? WebResult.Text(verified.Error!.Code, 400) : WebResult.Text("len=" + verified.Value!.Length);
                }, "POST").AllowAnonymous().AllowCrossSitePost();
            }))
        });
    }

    [Theory]
    [InlineData("/text")]
    [InlineData("/json")]
    [InlineData("/bind")]
    [InlineData("/hook")]
    public async Task Regression_The_configured_body_limit_applies_to_the_body_readers(string path)
    {
        await using var host = await StartAsync(4 * 1024 * 1024);
        var text = new string('x', 1536 * 1024); // over the old fixed 1 MiB, under the configured 4 MiB
        var body = path == "/text" || path == "/hook" ? text : "{\"s\":\"" + text + "\"}";

        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Signature", Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(body))));
        using var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("len=" + (path == "/hook" ? body.Length : text.Length), await response.Content.ReadAsStringAsync());
    }
}
