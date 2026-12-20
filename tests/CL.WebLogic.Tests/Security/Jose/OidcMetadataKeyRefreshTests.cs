using System.Net;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Security.Jose;

// Security audit M13: tokens with unknown key ids must not cause a JWKS fetch per request.
public sealed class OidcMetadataKeyRefreshTests : IDisposable
{
    private const string JwksUri = "https://idp.test/jwks";
    private readonly GatedIssuer _issuer = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    private WebOidcMetadata Metadata() => new(new Factory(_issuer), _clock);

    [Fact]
    public async Task Concurrent_refreshes_share_one_fetch()
    {
        var metadata = Metadata();
        Assert.Single(await metadata.GetKeysAsync(JwksUri, refresh: false, CancellationToken.None));
        Assert.Equal(1, _issuer.Requests);
        _clock.Advance(TimeSpan.FromMinutes(1));

        _issuer.Gate = new TaskCompletionSource();
        var refreshes = Enumerable.Range(0, 20).Select(_ => metadata.GetKeysAsync(JwksUri, refresh: true, CancellationToken.None)).ToList();
        _issuer.Gate.SetResult();
        foreach (var keys in await Task.WhenAll(refreshes))
            Assert.Single(keys);
        Assert.Equal(2, _issuer.Requests);
    }

    [Fact]
    public async Task A_failed_refresh_starts_the_cooldown_too()
    {
        var metadata = Metadata();
        await metadata.GetKeysAsync(JwksUri, refresh: false, CancellationToken.None);
        _clock.Advance(TimeSpan.FromMinutes(1));

        _issuer.Fail = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => metadata.GetKeysAsync(JwksUri, refresh: true, CancellationToken.None));
        Assert.Equal(2, _issuer.Requests);

        // Within 30 seconds of that attempt the cached keys are answered without another request.
        for (var i = 0; i < 5; i++)
            Assert.Single(await metadata.GetKeysAsync(JwksUri, refresh: true, CancellationToken.None));
        Assert.Equal(2, _issuer.Requests);

        _clock.Advance(TimeSpan.FromSeconds(31));
        _issuer.Fail = false;
        Assert.Single(await metadata.GetKeysAsync(JwksUri, refresh: true, CancellationToken.None));
        Assert.Equal(3, _issuer.Requests);
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_shared_fetch()
    {
        var metadata = Metadata();
        _issuer.Gate = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        var impatient = metadata.GetKeysAsync(JwksUri, refresh: false, cancel.Token);
        var patient = metadata.GetKeysAsync(JwksUri, refresh: false, CancellationToken.None);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
        _issuer.Gate.SetResult();
        Assert.Single(await patient);
        Assert.Equal(1, _issuer.Requests);
    }

    public void Dispose() => _issuer.Dispose();

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    // Answers the key set, optionally after a gate opens, or fails.
    private sealed class GatedIssuer : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        public TaskCompletionSource? Gate { get; set; }

        public bool Fail { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            if (Gate is { } gate)
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (Fail)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"keys":[{"kty":"EC","kid":"k1","use":"sig","alg":"ES256","crv":"P-256","x":"f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU","y":"x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0"}]}""", System.Text.Encoding.UTF8, "application/json")
            };
        }
    }
}
