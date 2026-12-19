using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Outbound.Services;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Outbound;

public sealed class OutboundSenderTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpStatusCode> answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add(request.RequestUri + " " + body);
            return new HttpResponseMessage(answer(request));
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static WebOutboundMessage Message(string url, string body = "x") => new() { Url = new Uri(url), Body = System.Text.Encoding.UTF8.GetBytes(body) };

    [Theory]
    [InlineData("https://rp.example/logout", true)]
    [InlineData("https://8.8.8.8/hook", true)]
    [InlineData("http://rp.example/logout", false)]
    [InlineData("https://user:pw@rp.example/", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData("https://app.localhost/x", false)]
    [InlineData("https://127.0.0.1/x", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://[::1]/x", false)]
    [InlineData("https://10.1.2.3/x", false)]
    public void Only_public_https_urls_are_allowed(string url, bool allowed) =>
        Assert.Equal(allowed, WebOutboundSender.IsAllowedUrl(new Uri(url)));

    [Fact]
    public async Task Failed_messages_are_retried_and_a_failing_host_trips_the_breaker()
    {
        var failures = 2;
        var handler = new Handler(r => r.RequestUri!.Host == "ok.example" && Interlocked.Decrement(ref failures) < 0 ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable);
        var time = new ManualTimeProvider();
        var config = new WebLogicConfig();
        config.Outbound.BreakerFailures = 3;
        using var sender = new WebOutboundSender(new Factory(handler), new WebLogicConfigHolder(config), time);
        await sender.StartAsync(CancellationToken.None);

        Assert.False(sender.Enqueue(Message("http://ok.example/hook")));
        Assert.True(sender.Enqueue(Message("https://ok.example/hook", "a")));
        // Retries wait 2 s, then 10 s: keep the clock moving until the third try succeeds.
        await WaitAsync(() => handler.Requests.Count == 3 && sender.Pending == 0, () => time.Advance(TimeSpan.FromSeconds(1)));
        Assert.All(handler.Requests, r => Assert.Equal("https://ok.example/hook a", r));

        // Three failures in a row open the breaker: the next sends skip the host until it closes.
        for (var i = 0; i < 3; i++)
            Assert.False(await sender.SendAsync(Message("https://down.example/"), CancellationToken.None));
        var before = handler.Requests.Count;
        Assert.False(await sender.SendAsync(Message("https://down.example/"), CancellationToken.None));
        Assert.Equal(before, handler.Requests.Count);
        time.Advance(TimeSpan.FromSeconds(61));
        Assert.False(await sender.SendAsync(Message("https://down.example/"), CancellationToken.None));
        Assert.Equal(before + 1, handler.Requests.Count);
        await sender.StopAsync(CancellationToken.None);
    }

    private static async Task WaitAsync(Func<bool> condition, Action? tick = null)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            tick?.Invoke();
            await Task.Delay(10);
        }
        Assert.True(condition());
    }
}
