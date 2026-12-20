using CL.WebLogic.Bots.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Outbound.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace CL.WebLogic.IntegrationTests.Outbound;

public sealed class GuardedHttpClientTests
{
    [Theory]
    [InlineData(WebOutboundSender.HttpClientName)]
    [InlineData(HttpBotRangeSource.HttpClientName)]
    public async Task Regression_Guarded_clients_never_go_through_a_proxy(string name) // security audit M5
    {
        // With a proxy (system or HTTPS_PROXY) the connect callback only saw the proxy's address,
        // and the proxy then reached internal hosts on the client's behalf.
        await using var host = await SecurityTestSite.StartAsync();
        var options = host.Services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(name);
        var builder = host.Services.GetRequiredService<HttpMessageHandlerBuilder>();
        builder.Name = name;
        foreach (var action in options.HttpMessageHandlerBuilderActions)
            action(builder);

        var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }
}
