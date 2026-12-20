using System.Net.Http.Json;
using System.Threading.Channels;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Seo.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// The <see cref="IWebIndexNow"/> of <c>web.AddSitemap(...)</c>: a bounded queue (100,000 URLs; more are dropped with a
/// warning), a delay to gather a burst of edits, de-duplication, and posts of at most 10,000 URLs through the
/// <c>weblogic-indexnow</c> HTTP client. A failed post is logged, not retried: the sitemap's <c>lastmod</c> still tells
/// crawlers later.
/// </summary>
public sealed partial class WebIndexNowService : BackgroundService, IWebIndexNow
{
    /// <summary>Name of the HTTP client.</summary>
    public const string HttpClientName = "weblogic-indexnow";

    /// <summary>Most URLs per post (the protocol's limit).</summary>
    public const int MaxUrlsPerPost = 10_000;

    private const int QueueCapacity = 100_000;

    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueCapacity)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true
    });
    private readonly WebSitemapOptions _options;
    private readonly WebLogicConfigHolder _config;
    private readonly IHttpClientFactory _clients;
    private readonly TimeProvider _time;
    private readonly ILogger<WebIndexNowService>? _logger;
    // One Submit call is written as a whole and a batch is read as a whole, so a call never splits across two posts
    // (with no delay, the reader used to take the first URL of a call and post the rest, duplicates included, again).
    private readonly Lock _gate = new();
    private int _warnedFull;

    /// <summary>Creates the service.</summary>
    public WebIndexNowService(WebSitemapOptions options, WebLogicConfigHolder config, IHttpClientFactory clients, TimeProvider? time = null, ILogger<WebIndexNowService>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    /// <inheritdoc/>
    public void Submit(IEnumerable<string> pathsOrUrls)
    {
        ArgumentNullException.ThrowIfNull(pathsOrUrls);
        if (_options.IndexNowKey is null)
            return;
        var items = pathsOrUrls.Where(item => !string.IsNullOrWhiteSpace(item)).ToList();
        var full = false;
        lock (_gate)
        {
            foreach (var item in items)
                full |= !_queue.Writer.TryWrite(item);
        }
        if (full && Interlocked.Exchange(ref _warnedFull, 1) == 0 && _logger is not null)
            LogQueueFull(_logger, QueueCapacity);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reader = _queue.Reader;
        while (await reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
        {
            if (_options.IndexNowDelaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(_options.IndexNowDelaySeconds), _time, stoppingToken).ConfigureAwait(false);
            Interlocked.Exchange(ref _warnedFull, 0);

            var baseUrl = _config.Current.PublicBaseUrl.Trim().TrimEnd('/');
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var site))
            {
                while (reader.TryRead(out _)) { }
                if (_logger is not null)
                    LogNoBaseUrl(_logger);
                continue;
            }

            var items = new List<string>();
            lock (_gate)
            {
                while (reader.TryRead(out var item))
                    items.Add(item);
            }
            var urls = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (Absolute(item, baseUrl, site) is { } url && seen.Add(url))
                    urls.Add(url);
            }
            foreach (var batch in urls.Chunk(MaxUrlsPerPost))
                await PostAsync(site, baseUrl, batch, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task PostAsync(Uri site, string baseUrl, string[] urls, CancellationToken cancellationToken)
    {
        try
        {
            var client = _clients.CreateClient(HttpClientName);
            using var response = await client.PostAsJsonAsync(_options.IndexNowEndpoint, new
            {
                host = site.Host,
                key = _options.IndexNowKey,
                keyLocation = baseUrl + "/" + _options.IndexNowKey + ".txt",
                urlList = urls
            }, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode && _logger is not null)
                LogRejected(_logger, (int)response.StatusCode, urls.Length);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            if (_logger is not null)
                LogFailed(_logger, ex, urls.Length);
        }
    }

    private static string? Absolute(string item, string baseUrl, Uri site)
    {
        if (item.StartsWith('/') && !item.StartsWith("//", StringComparison.Ordinal) && !item.Any(char.IsControl))
            return Uri.TryCreate(baseUrl + item, UriKind.Absolute, out var local) ? local.AbsoluteUri : null;
        return Uri.TryCreate(item, UriKind.Absolute, out var uri) && uri.Scheme == site.Scheme
            && string.Equals(uri.Host, site.Host, StringComparison.OrdinalIgnoreCase) && uri.Port == site.Port
            ? uri.AbsoluteUri
            : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow queue is full ({Capacity} URLs); further URLs are dropped until it drains.")]
    private static partial void LogQueueFull(ILogger logger, int capacity);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow: PublicBaseUrl is not set; submitted URLs were dropped.")]
    private static partial void LogNoBaseUrl(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow answered {Status} to a post of {Count} URLs.")]
    private static partial void LogRejected(ILogger logger, int status, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow post of {Count} URLs failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception, int count);
}
