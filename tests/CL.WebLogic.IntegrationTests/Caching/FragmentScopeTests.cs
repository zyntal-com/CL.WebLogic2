using CL.WebLogic.Caching.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Caching;

/// <summary>Security audit L28: a fragment factory can get a DI scope of its own.</summary>
public sealed class FragmentScopeTests
{
    private sealed class ScopedThing : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task A_scoped_factory_gets_services_from_its_own_scope()
    {
        ScopedThing? used = null;
        await using var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            ConfigureServices = s => s.AddScoped<ScopedThing>(),
            ConfigureWebLogic = web => web.AddContributor(new DelegateContributor(b => b.MapPage("/frag", async (r, ct) =>
            {
                var own = await r.Cache.GetOrAddAsync("frag", (sp, _) =>
                {
                    used = sp.GetRequiredService<ScopedThing>();
                    return ValueTask.FromResult(ReferenceEquals(used, r.GetRequiredService<ScopedThing>()) ? "request-scope" : "own-scope");
                }, new WebFragmentCacheOptions { Duration = TimeSpan.FromMinutes(1) }, ct);
                return WebResult.Text(own);
            }).AllowAnonymous()))
        });

        Assert.Equal("own-scope", await host.Client.GetStringAsync("/frag"));
        Assert.True(used!.Disposed); // the factory's scope ends with the factory
    }
}
