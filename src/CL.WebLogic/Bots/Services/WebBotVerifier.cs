using System.Collections.Concurrent;
using System.Net;
using CL.WebLogic.Bots.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Services;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Bots.Services;

/// <summary>
/// Checks that a request naming a known crawler comes from it. Published IP ranges come first: they are downloaded in
/// the background the first time that crawler visits, and again every <c>bots.rangeRefreshHours</c>. Forward-confirmed
/// reverse DNS is the fallback (the PTR name must end in one of the crawler's domains and resolve back to the address),
/// with a timeout, one lookup per address at a time, a cap on concurrent lookups and a bounded cache. Anything
/// undecided is <see cref="WebBotVerification.Unknown"/>. State is kept in this process.
/// </summary>
public sealed partial class WebBotVerifier : Security.Services.IWebNodeLocalStore, IDisposable
{
    private const int MaxCachedResults = 10_000;
    private static readonly TimeSpan DecidedFor = TimeSpan.FromHours(6);
    private static readonly TimeSpan UnknownFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryRangesAfter = TimeSpan.FromMinutes(15);

    private readonly WebLogicConfigHolder _config;
    private readonly IWebBotDns _dns;
    private readonly IWebBotRangeSource _ranges;
    private readonly TimeProvider _time;
    private readonly ILogger<WebBotVerifier>? _logger;
    private readonly ConcurrentDictionary<string, RangeState> _rangeStates = new(StringComparer.Ordinal);
    // Bounded, expired entries first: a flood of new addresses no longer empties the whole cache at once.
    private readonly BoundedTtlCache<WebBotVerification> _results;
    private readonly ConcurrentDictionary<string, Lazy<Task<WebBotVerification>>> _inflight = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private SemaphoreSlim? _lookups;
    private int _lookupLimit;

    /// <summary>Creates the verifier.</summary>
    public WebBotVerifier(WebLogicConfigHolder config, IWebBotDns dns, IWebBotRangeSource ranges, TimeProvider? time = null, ILogger<WebBotVerifier>? logger = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _dns = dns ?? throw new ArgumentNullException(nameof(dns));
        _ranges = ranges ?? throw new ArgumentNullException(nameof(ranges));
        _time = time ?? TimeProvider.System;
        _logger = logger;
        _results = new BoundedTtlCache<WebBotVerification>(MaxCachedResults, _time);
        var path = config.Current.Bots.CatalogPath;
        Catalog = string.IsNullOrWhiteSpace(path) ? WebBotCatalog.BuiltIn() : WebBotCatalog.Parse(File.ReadAllText(path));
    }

    /// <summary>The crawler catalog in use.</summary>
    public WebBotCatalog Catalog { get; }

    /// <summary>Whether <paramref name="address"/> belongs to <paramref name="bot"/>.</summary>
    public async ValueTask<WebBotVerification> VerifyAsync(WebBotDefinition bot, IPAddress address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(address);
        if (!bot.CanVerify)
            return WebBotVerification.Unknown;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        var now = _time.GetUtcNow();
        if (bot.IpRanges.Count > 0 && Networks(bot, now) is { } networks)
        {
            if (networks.Any(n => n.Contains(address)))
                return WebBotVerification.Verified;
            if (bot.ReverseDns.Count == 0)
                return WebBotVerification.Fake;
        }
        if (bot.ReverseDns.Count == 0)
            return WebBotVerification.Unknown;

        var key = bot.Name + "|" + address;
        if (_results.TryGet(key, out var cached))
            return cached;

        // The lookup removes its own entry when it ends, so a caller that gives up (client abort) cannot leave a finished
        // lookup behind to answer for the key after its result expired.
        var lazy = _inflight.GetOrAdd(key, _ => NewLookup(bot, address, key));
        return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private Lazy<Task<WebBotVerification>> NewLookup(WebBotDefinition bot, IPAddress address, string key)
    {
        Lazy<Task<WebBotVerification>>? lazy = null;
        lazy = new Lazy<Task<WebBotVerification>>(() => LookUpOnceAsync(bot, address, key, lazy!));
        return lazy;
    }

    private async Task<WebBotVerification> LookUpOnceAsync(WebBotDefinition bot, IPAddress address, string key, Lazy<Task<WebBotVerification>> self)
    {
        try
        {
            return await LookUpAsync(bot, address, key).ConfigureAwait(false);
        }
        finally
        {
            _inflight.TryRemove(new KeyValuePair<string, Lazy<Task<WebBotVerification>>>(key, self));
        }
    }

    /// <summary>Lookups in progress (tests).</summary>
    internal int InflightCount => _inflight.Count;

    // The bot's published networks when loaded; starts a background download when missing or old.
    private IReadOnlyList<IPNetwork>? Networks(WebBotDefinition bot, DateTimeOffset now)
    {
        var state = _rangeStates.GetOrAdd(bot.Name, _ => new RangeState());
        var refreshAfter = TimeSpan.FromHours(_config.Current.Bots.RangeRefreshHours);
        lock (state)
        {
            var due = state.Loading is null
                && (state.Networks is null ? state.FailedAt is not { } failed || now - failed >= RetryRangesAfter : now - state.LoadedAt >= refreshAfter);
            if (due)
                state.Loading = Task.Run(() => LoadRangesAsync(bot, state));
            return state.Networks;
        }
    }

    private async Task LoadRangesAsync(WebBotDefinition bot, RangeState state)
    {
        try
        {
            var networks = new List<IPNetwork>();
            foreach (var url in bot.IpRanges)
                networks.AddRange(await _ranges.FetchAsync(url, CancellationToken.None).ConfigureAwait(false));
            lock (state)
            {
                state.Networks = networks;
                state.LoadedAt = _time.GetUtcNow();
                state.FailedAt = null;
            }
        }
        catch (Exception ex)
        {
            lock (state)
                state.FailedAt = _time.GetUtcNow();
            if (_logger is not null)
                LogRangesFailed(_logger, ex, bot.Name);
        }
        finally
        {
            lock (state)
                state.Loading = null;
        }
    }

    /// <summary>Waits for range downloads in progress (tests).</summary>
    internal async Task WaitForRangesAsync()
    {
        foreach (var state in _rangeStates.Values)
        {
            Task? loading;
            lock (state)
                loading = state.Loading;
            if (loading is not null)
                await loading.ConfigureAwait(false);
        }
    }

    private async Task<WebBotVerification> LookUpAsync(WebBotDefinition bot, IPAddress address, string key)
    {
        var config = _config.Current.Bots;
        var lookups = Lookups(config.MaxConcurrentDnsChecks);
        if (!await lookups.WaitAsync(0).ConfigureAwait(false))
            return WebBotVerification.Unknown; // too many at once: decide nothing, cache nothing
        WebBotVerification result;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(config.DnsTimeoutMilliseconds), _time);
            result = await ForwardConfirmedAsync(bot, address, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = WebBotVerification.Unknown;
        }
        finally
        {
            lookups.Release();
        }

        _results.Set(key, result, result == WebBotVerification.Unknown ? UnknownFor : DecidedFor);
        return result;
    }

    private async Task<WebBotVerification> ForwardConfirmedAsync(WebBotDefinition bot, IPAddress address, CancellationToken cancellationToken)
    {
        var host = (await _dns.ReverseAsync(address, cancellationToken).ConfigureAwait(false))?.TrimEnd('.').ToLowerInvariant();
        if (host is null || !bot.ReverseDns.Any(suffix => host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)))
            return WebBotVerification.Fake;
        var addresses = await _dns.ForwardAsync(host, cancellationToken).ConfigureAwait(false);
        return addresses.Any(a => (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).Equals(address)) ? WebBotVerification.Verified : WebBotVerification.Fake;
    }

    private SemaphoreSlim Lookups(int limit)
    {
        lock (_gate)
        {
            if (_lookups is null || _lookupLimit != limit)
            {
                _lookups = new SemaphoreSlim(limit, limit);
                _lookupLimit = limit;
            }
            return _lookups;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not download the published IP ranges of {Bot}; reverse DNS is used until the next try.")]
    private static partial void LogRangesFailed(ILogger logger, Exception exception, string bot);

    private sealed class RangeState
    {
        public IReadOnlyList<IPNetwork>? Networks { get; set; }
        public DateTimeOffset LoadedAt { get; set; }
        public DateTimeOffset? FailedAt { get; set; }
        public Task? Loading { get; set; }
    }

    /// <inheritdoc/>
    public void Dispose() => _lookups?.Dispose();
}
