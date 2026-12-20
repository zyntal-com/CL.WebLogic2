using System.Net;
using CL.WebLogic.Bots.Models;
using CL.WebLogic.Bots.Services;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Stages;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Bots;

public sealed class BotTests
{
    private sealed class FakeDns : IWebBotDns
    {
        public Dictionary<string, string> Ptr { get; } = [];
        public Dictionary<string, IPAddress[]> A { get; } = [];
        public int ReverseCalls;
        public TaskCompletionSource? Gate { get; set; }

        public async Task<string?> ReverseAsync(IPAddress address, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref ReverseCalls);
            if (Gate is { } gate)
                await gate.Task.WaitAsync(cancellationToken);
            return Ptr.GetValueOrDefault(address.ToString());
        }

        public Task<IPAddress[]> ForwardAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(A.GetValueOrDefault(host) ?? []);
    }

    private sealed class FakeRanges : IWebBotRangeSource
    {
        public Dictionary<string, string> Files { get; } = [];
        public int Calls;

        public Task<IReadOnlyList<IPNetwork>> FetchAsync(string url, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Files.TryGetValue(url, out var json)
                ? Task.FromResult(HttpBotRangeSource.Parse(System.Text.Encoding.UTF8.GetBytes(json)))
                : Task.FromException<IReadOnlyList<IPNetwork>>(new HttpRequestException("down"));
        }
    }

    private static WebBotVerifier Verifier(FakeDns dns, FakeRanges ranges, TimeProvider time, Action<BotsConfig>? configure = null)
    {
        var config = new WebLogicConfig();
        configure?.Invoke(config.Bots);
        return new WebBotVerifier(new WebLogicConfigHolder(config), dns, ranges, time);
    }

    private static WebBotDefinition Bot(WebBotVerifier verifier, string name) => verifier.Catalog.Bots.Single(b => b.Name == name);

    [Fact]
    public void The_built_in_catalog_matches_user_agents_precisely()
    {
        var catalog = WebBotCatalog.BuiltIn();
        Assert.Equal("Googlebot", catalog.Match("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)")?.Name);
        Assert.Equal("ChatGPT-User", catalog.Match("Mozilla/5.0 AppleWebKit/537.36; compatible; ChatGPT-User/1.0")?.Name);
        Assert.Equal("GPTBot", catalog.Match("Mozilla/5.0 AppleWebKit/537.36; compatible; GPTBot/1.2")?.Name);
        Assert.Null(catalog.Match("Mozilla/5.0 (Windows NT 10.0) Chrome/130"));
        Assert.Contains(catalog.Bots, b => b.Name == "Google-Extended" && b.UserAgent is null && b.Category == WebBotCategory.AiTraining);
    }

    [Theory]
    [InlineData("""{ "bots": [ { "name": "A", "robotsToken": "has space" } ] }""")]
    [InlineData("""{ "bots": [ { "name": "A", "category": "weird" } ] }""")]
    [InlineData("""{ "bots": [ { "name": "A", "ipRanges": ["http://insecure.example/r.json"] } ] }""")]
    [InlineData("""{ "bots": [ { "name": "A" }, { "name": "a" } ] }""")]
    [InlineData("""{ "nope": 1 }""")]
    public void Malformed_catalogs_are_refused(string json) =>
        Assert.Throws<InvalidDataException>(() => WebBotCatalog.Parse(json));

    [Fact]
    public void Robots_txt_disallows_the_chosen_categories_and_signals_content_use()
    {
        var bots = new BotsConfig { AiTraining = "disallow", ContentSignals = true };
        var text = WebRobotsBuilder.Build("User-agent: *\nDisallow: /search\n", bots, WebBotCatalog.BuiltIn(), "https://example.com/sitemap.xml");

        Assert.StartsWith("# AI training crawlers (bots.aiTraining): disallowed\nUser-agent: GPTBot\nUser-agent: ClaudeBot\n", text);
        Assert.Contains("User-agent: Google-Extended\n", text);
        Assert.Contains("Disallow: /\n\nUser-agent: *\nContent-Signal: search=yes, ai-input=yes, ai-train=no\nDisallow: /search\n", text);
        Assert.EndsWith("\nSitemap: https://example.com/sitemap.xml\n", text);
        Assert.DoesNotContain("OAI-SearchBot", text);
        Assert.DoesNotContain("Googlebot", text);

        // Default: everything allowed, the site's text unchanged.
        Assert.Equal("User-agent: *\nDisallow:\n", WebRobotsBuilder.Build("User-agent: *\nDisallow:\n", new BotsConfig(), WebBotCatalog.BuiltIn(), null));
        // A content signal without a * group gets one.
        Assert.Equal("User-agent: *\nContent-Signal: search=yes, ai-input=no, ai-train=yes\nAllow: /\n",
            WebRobotsBuilder.Build("", new BotsConfig { AiSearch = "disallow", ContentSignals = true }, new WebBotCatalog([], ""), null));
    }

    [Fact]
    public async Task Published_ranges_verify_crawlers_once_downloaded_and_reverse_dns_covers_until_then()
    {
        var dns = new FakeDns();
        var ranges = new FakeRanges();
        var time = new ManualTimeProvider();
        var verifier = Verifier(dns, ranges, time);
        var google = Bot(verifier, "Googlebot");
        ranges.Files[google.IpRanges[0]] = """{ "prefixes": [ { "ipv4Prefix": "66.249.64.0/27" }, { "ipv6Prefix": "2001:4860:4801:10::/64" } ] }""";
        dns.Ptr["66.249.64.1"] = "crawl-66-249-64-1.googlebot.com.";
        dns.A["crawl-66-249-64-1.googlebot.com"] = [IPAddress.Parse("66.249.64.1")];

        // First visit: ranges start downloading; reverse DNS decides.
        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(google, IPAddress.Parse("66.249.64.1"), CancellationToken.None));
        await verifier.WaitForRangesAsync();

        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(google, IPAddress.Parse("66.249.64.20"), CancellationToken.None));
        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(google, IPAddress.Parse("::ffff:66.249.64.21"), CancellationToken.None));
        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(google, IPAddress.Parse("2001:4860:4801:10::1"), CancellationToken.None));

        // Outside the ranges and no googlebot.com PTR: fake. A PTR that does not resolve back: fake too.
        Assert.Equal(WebBotVerification.Fake, await verifier.VerifyAsync(google, IPAddress.Parse("203.0.113.9"), CancellationToken.None));
        dns.Ptr["203.0.113.10"] = "evil.googlebot.com.attacker.net";
        Assert.Equal(WebBotVerification.Fake, await verifier.VerifyAsync(google, IPAddress.Parse("203.0.113.10"), CancellationToken.None));
        dns.Ptr["203.0.113.11"] = "x.googlebot.com";
        dns.A["x.googlebot.com"] = [IPAddress.Parse("66.249.64.1")];
        Assert.Equal(WebBotVerification.Fake, await verifier.VerifyAsync(google, IPAddress.Parse("203.0.113.11"), CancellationToken.None));
        Assert.Equal(1, ranges.Calls);

        // Ranges only (GPTBot): outside them is fake without DNS; before they load it is unknown.
        var gpt = Bot(verifier, "GPTBot");
        Assert.Equal(WebBotVerification.Unknown, await verifier.VerifyAsync(gpt, IPAddress.Parse("20.0.0.1"), CancellationToken.None));
        await verifier.WaitForRangesAsync(); // download fails (no file)
        Assert.Equal(WebBotVerification.Unknown, await verifier.VerifyAsync(gpt, IPAddress.Parse("20.0.0.1"), CancellationToken.None));
        ranges.Files[gpt.IpRanges[0]] = """{ "prefixes": [ { "ipv4Prefix": "20.0.0.0/24" } ] }""";
        time.Advance(TimeSpan.FromMinutes(16)); // retried after a failure
        await verifier.VerifyAsync(gpt, IPAddress.Parse("20.0.0.1"), CancellationToken.None);
        await verifier.WaitForRangesAsync();
        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(gpt, IPAddress.Parse("20.0.0.1"), CancellationToken.None));
        Assert.Equal(WebBotVerification.Fake, await verifier.VerifyAsync(gpt, IPAddress.Parse("20.0.1.1"), CancellationToken.None));

        // Neither ranges nor DNS (ClaudeBot): never decided.
        Assert.Equal(WebBotVerification.Unknown, await verifier.VerifyAsync(Bot(verifier, "ClaudeBot"), IPAddress.Parse("1.2.3.4"), CancellationToken.None));
    }

    [Fact]
    public async Task Reverse_dns_runs_once_per_address_is_cached_and_capped()
    {
        var dns = new FakeDns { Gate = new TaskCompletionSource() };
        var verifier = Verifier(dns, new FakeRanges(), new ManualTimeProvider(), b => b.MaxConcurrentDnsChecks = 1);
        var yandex = Bot(verifier, "YandexBot");
        dns.Ptr["5.255.250.1"] = "spider.yandex.com";
        dns.A["spider.yandex.com"] = [IPAddress.Parse("5.255.250.1")];

        var first = verifier.VerifyAsync(yandex, IPAddress.Parse("5.255.250.1"), CancellationToken.None).AsTask();
        var second = verifier.VerifyAsync(yandex, IPAddress.Parse("5.255.250.1"), CancellationToken.None).AsTask();
        // Over the cap: undecided at once instead of queueing.
        Assert.Equal(WebBotVerification.Unknown, await verifier.VerifyAsync(yandex, IPAddress.Parse("5.255.250.2"), CancellationToken.None));

        dns.Gate.SetResult();
        Assert.Equal(WebBotVerification.Verified, await first);
        Assert.Equal(WebBotVerification.Verified, await second);
        Assert.Equal(WebBotVerification.Verified, await verifier.VerifyAsync(yandex, IPAddress.Parse("5.255.250.1"), CancellationToken.None));
        Assert.Equal(1, dns.ReverseCalls);
    }

    [Fact]
    public async Task A_lookup_abandoned_by_its_caller_does_not_outlive_its_result() // L24
    {
        var dns = new FakeDns { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var time = new ManualTimeProvider();
        var verifier = Verifier(dns, new FakeRanges(), time);
        var yandex = Bot(verifier, "YandexBot");
        var address = IPAddress.Parse("5.255.250.1");
        dns.Ptr["5.255.250.1"] = "spider.yandex.com";
        dns.A["spider.yandex.com"] = [address];

        using var abort = new CancellationTokenSource();
        var aborted = verifier.VerifyAsync(yandex, address, abort.Token).AsTask();
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => aborted);
        dns.Gate.SetResult();
        for (var i = 0; i < 200 && verifier.InflightCount > 0; i++)
            await Task.Delay(10);
        Assert.Equal(0, verifier.InflightCount);

        // After the result expires, the address is looked up again instead of getting the old answer back.
        time.Advance(TimeSpan.FromHours(7));
        dns.Ptr["5.255.250.1"] = "evil.example.com";
        Assert.Equal(WebBotVerification.Fake, await verifier.VerifyAsync(yandex, address, CancellationToken.None));
    }

    [Fact]
    public async Task A_flood_of_new_addresses_does_not_empty_the_whole_cache() // security audit INFO-01
    {
        var dns = new FakeDns();
        var verifier = Verifier(dns, new FakeRanges(), new ManualTimeProvider());
        var yandex = Bot(verifier, "YandexBot");
        var addresses = Enumerable.Range(0, 10_001).Select(i => new IPAddress([10, (byte)(i >> 16), (byte)(i >> 8), (byte)i])).ToArray();
        foreach (var address in addresses)
            await verifier.VerifyAsync(yandex, address, CancellationToken.None);

        // Clearing everything at 10,000 entries sent nearly every address back to DNS; trimming keeps most of them.
        var before = dns.ReverseCalls;
        foreach (var address in addresses)
            await verifier.VerifyAsync(yandex, address, CancellationToken.None);
        Assert.True(dns.ReverseCalls - before < 2_000, $"{dns.ReverseCalls - before} lookups again");
    }

    [Fact]
    public async Task A_slow_dns_answer_is_undecided()
    {
        var dns = new FakeDns { Gate = new TaskCompletionSource() };
        var verifier = Verifier(dns, new FakeRanges(), TimeProvider.System, b => b.DnsTimeoutMilliseconds = 100);
        Assert.Equal(WebBotVerification.Unknown, await verifier.VerifyAsync(Bot(verifier, "Baiduspider"), IPAddress.Parse("180.76.15.1"), CancellationToken.None));
    }

    [Fact]
    public void Range_files_cannot_widen_a_crawler_to_everyone() // security audit HIGH-08
    {
        var networks = HttpBotRangeSource.Parse(
            "{\"prefixes\":[{\"ipv4Prefix\":\"0.0.0.0/0\"},{\"ipv6Prefix\":\"::/0\"},{\"ipv4Prefix\":\"10.0.0.0/8\"},{\"ipv4Prefix\":\"66.249.64.0/27\"}]}"u8);
        Assert.Equal([IPNetwork.Parse("66.249.64.0/27")], networks);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("203.0.113.5", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("fe80::1", false)]
    [InlineData("64:ff9b::a9fe:a9fe", false)] // security audit MED-07: NAT64 of 169.254.169.254
    [InlineData("64:ff9b::808:808", true)] // NAT64 of 8.8.8.8
    [InlineData("2002:a00:1::1", false)] // 6to4 of 10.0.0.1
    [InlineData("2001:0:4136:e378::1", false)] // Teredo
    [InlineData("::a00:1", false)] // IPv4-compatible 10.0.0.1
    public void Only_public_addresses_can_be_refused(string address, bool isPublic) =>
        Assert.Equal(isPublic, BotVerificationStage.IsPublic(IPAddress.Parse(address)));
}
