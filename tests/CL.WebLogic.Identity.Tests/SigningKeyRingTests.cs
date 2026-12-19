using System.Text.Json.Nodes;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Testing.Services;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Identity.Tests;

public sealed class SigningKeyRingTests
{
    [Fact]
    public async Task Keys_are_published_ahead_take_over_on_schedule_and_retire_after_the_longest_token()
    {
        var clock = new ManualTimeProvider();
        var options = new WebIdentityProviderOptions { KeyRotationInterval = TimeSpan.FromDays(10), KeyPublishAhead = TimeSpan.FromDays(1) };
        var store = new InMemorySigningKeyStore();
        var ring = new WebSigningKeyRing(store, new EphemeralDataProtectionProvider(), options, clock);

        var first = await SignedKidAsync(ring);
        Assert.Single(await ring.GetKeysAsync(CancellationToken.None));

        clock.Advance(TimeSpan.FromDays(9) + TimeSpan.FromMinutes(6));
        Assert.Equal(first, await SignedKidAsync(ring));
        Assert.Equal(2, (await ring.GetKeysAsync(CancellationToken.None)).Count); // the next key is published, not used

        clock.Advance(TimeSpan.FromDays(1));
        var second = await SignedKidAsync(ring);
        Assert.NotEqual(first, second);
        var keys = await ring.GetKeysAsync(CancellationToken.None);
        Assert.NotNull(keys.Single(k => k.KeyId == first).RetiredAt); // still published for tokens it signed

        clock.Advance(options.LongestSignedTokenLifetime + TimeSpan.FromMinutes(11));
        Assert.DoesNotContain(await ring.GetKeysAsync(CancellationToken.None), k => k.KeyId == first);

        // Private keys are stored encrypted, never as plain JWK private parts.
        Assert.All(await store.LoadAsync(CancellationToken.None), k => Assert.DoesNotContain("\"d\"", k.PublicJwk, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tokens_signed_by_the_ring_verify_with_its_public_keys()
    {
        var ring = new WebSigningKeyRing(new InMemorySigningKeyStore(), new EphemeralDataProtectionProvider(), new WebIdentityProviderOptions());
        var token = await ring.SignAsync("JWT", new JsonObject { ["sub"] = "x" }, CancellationToken.None);
        Assert.True(WebJwt.TryParse(token, out var jwt));
        var keys = await ring.GetPublicKeysAsync(CancellationToken.None);
        Assert.True(keys.Single().Verify(jwt));
    }

    [Theory]
    [InlineData("https://app.test/cb", true)]
    [InlineData("http://127.0.0.1:7000/cb", true)]
    [InlineData("http://localhost/cb", true)]
    [InlineData("http://app.test/cb", false)]
    [InlineData("https://app.test/cb#x", false)]
    [InlineData("https://user@app.test/cb", false)]
    [InlineData("/cb", false)]
    public void Redirect_uris_must_be_https_or_loopback(string uri, bool ok) => Assert.Equal(ok, WebIdentityProviderOptions.IsRedirectUri(uri));

    [Fact]
    public void Invalid_clients_are_refused_at_startup()
    {
        var options = new WebIdentityProviderOptions();
        options.AddClient(new WebOidcClient { ClientId = "a", RedirectUris = ["https://a.test/cb"] });
        options.AddClient(new WebOidcClient { ClientId = "b", Type = WebOidcClientType.Public, GrantTypes = ["client_credentials"], AllowedScopes = ["nope"] });
        var error = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("'a' is confidential but has no secret", error.Message, StringComparison.Ordinal);
        Assert.Contains("'b' is public and cannot use client credentials", error.Message, StringComparison.Ordinal);
        Assert.Contains("scope 'nope' is not declared", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new WebOidcClient { ClientId = "c" }.AddSecret("short"));
    }

    private static async Task<string> SignedKidAsync(WebSigningKeyRing ring)
    {
        var token = await ring.SignAsync("JWT", new JsonObject(), CancellationToken.None);
        Assert.True(WebJwt.TryParse(token, out var jwt));
        return jwt.KeyId!;
    }
}
