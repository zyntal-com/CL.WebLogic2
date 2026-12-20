using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Security.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Outbound.Services;

/// <summary>
/// The <see cref="IWebOutboundSender"/>: a bounded queue (<c>outbound.maxQueue</c>), four sends at a time, retries
/// with growing delays (<c>outbound.maxAttempts</c>), a circuit breaker per host, and the <c>weblogic-outbound</c> HTTP
/// client whose connections only reach public addresses (<see cref="ConnectAsync"/>) and never follow redirects.
/// </summary>
public sealed partial class WebOutboundSender : BackgroundService, IWebOutboundSender
{
    /// <summary>Name of the HTTP client.</summary>
    public const string HttpClientName = "weblogic-outbound";

    private static readonly TimeSpan[] Delays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    private readonly Channel<(WebOutboundMessage Message, int Attempt)> _queue;
    private readonly IHttpClientFactory _clients;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;
    private readonly ILogger<WebOutboundSender>? _logger;
    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset OpenUntil)> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private int _pending;

    /// <summary>Creates the sender.</summary>
    public WebOutboundSender(IHttpClientFactory clients, WebLogicConfigHolder config, TimeProvider? time = null, ILogger<WebOutboundSender>? logger = null)
    {
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
        _logger = logger;
        _queue = Channel.CreateUnbounded<(WebOutboundMessage, int)>(new UnboundedChannelOptions { SingleReader = false });
    }

    /// <summary>Messages queued or waiting for a retry.</summary>
    public int Pending => Volatile.Read(ref _pending);

    /// <inheritdoc/>
    public bool Enqueue(WebOutboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsAllowedUrl(message.Url))
        {
            if (_logger is not null)
                LogRefusedUrl(_logger, message.Purpose, message.Url.GetLeftPart(UriPartial.Authority));
            return false;
        }
        if (Interlocked.Increment(ref _pending) > _config.Current.Outbound.MaxQueue)
        {
            Interlocked.Decrement(ref _pending);
            if (_logger is not null)
                LogQueueFull(_logger, message.Purpose);
            return false;
        }
        return _queue.Writer.TryWrite((message, 1));
    }

    /// <inheritdoc/>
    public async Task<bool> SendAsync(WebOutboundMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsAllowedUrl(message.Url))
            return false;
        var host = message.Url.Authority;
        if (_hosts.TryGetValue(host, out var state) && state.OpenUntil > _time.GetUtcNow())
            return false;
        var config = _config.Current.Outbound;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(config.TimeoutSeconds));
            using var request = new HttpRequestMessage(HttpMethod.Post, message.Url) { Content = new ByteArrayContent(message.Body) };
            request.Content.Headers.TryAddWithoutValidation("Content-Type", message.ContentType);
            foreach (var (name, value) in message.Headers)
                request.Headers.TryAddWithoutValidation(name, value);
            using var response = await _clients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var ok = response.IsSuccessStatusCode;
            Record(host, ok, config.BreakerFailures, config.BreakerSeconds);
            if (!ok && _logger is not null)
                LogRejected(_logger, message.Purpose, host, (int)response.StatusCode);
            return ok;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            Record(host, false, config.BreakerFailures, config.BreakerSeconds);
            if (_logger is not null)
                LogFailed(_logger, ex, message.Purpose, host);
            return false;
        }
    }

    /// <inheritdoc/>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, 4).Select(_ => WorkAsync(stoppingToken)));

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        await foreach (var (message, attempt) in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            if (await SendAsync(message, stoppingToken).ConfigureAwait(false) || attempt >= _config.Current.Outbound.MaxAttempts)
            {
                Interlocked.Decrement(ref _pending);
                continue;
            }
            var delay = Delays[Math.Min(attempt - 1, Delays.Length - 1)];
            _ = RetryLaterAsync(message, attempt + 1, delay, stoppingToken);
        }
    }

    private async Task RetryLaterAsync(WebOutboundMessage message, int attempt, TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, _time, stoppingToken).ConfigureAwait(false);
            if (!_queue.Writer.TryWrite((message, attempt)))
                Interlocked.Decrement(ref _pending);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Decrement(ref _pending);
        }
    }

    private void Record(string host, bool ok, int failuresToOpen, int openSeconds)
    {
        if (ok)
        {
            _hosts.TryRemove(host, out _);
            return;
        }
        _hosts.AddOrUpdate(host, _ => (1, failuresToOpen <= 1 ? _time.GetUtcNow().AddSeconds(openSeconds) : DateTimeOffset.MinValue),
            (_, s) => s.Failures + 1 >= failuresToOpen ? (0, _time.GetUtcNow().AddSeconds(openSeconds)) : (s.Failures + 1, s.OpenUntil));
        if (_hosts.Count > 10_000)
            _hosts.Clear();
    }

    /// <summary>True for absolute https URLs without user info whose host is not a literal non-public address.</summary>
    public static bool IsAllowedUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0 || url.Host.Length == 0)
            return false;
        if (IPAddress.TryParse(url.Host.Trim('[', ']'), out var literal))
            return WebNetworkPolicy.IsPublic(literal);
        return !url.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) && !url.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A handler whose connections only reach public addresses (<see cref="ConnectAsync"/>): no redirects, no cookies and
    /// no proxy. A proxy (the system one, or <c>HTTPS_PROXY</c>) would make the connect callback see only the proxy's
    /// address, and the proxy would then reach whatever the URL names, internal hosts included.
    /// </summary>
    public static SocketsHttpHandler CreateGuardedHandler() => new()
    {
        ConnectCallback = ConnectAsync,
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };

    /// <summary>
    /// The connect callback of the <c>weblogic-outbound</c> handler: resolves the host and connects only to a public
    /// address, so a name that resolves to an internal one (now or after a DNS change) is never reached.
    /// </summary>
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        var allowed = addresses.Where(WebNetworkPolicy.IsPublic).ToArray();
        if (allowed.Length == 0)
            throw new HttpRequestException($"{context.DnsEndPoint.Host} does not resolve to a public address; outbound requests only go to the public internet.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbound {Purpose} to {Origin} refused: only https URLs on the public internet are allowed.")]
    private static partial void LogRefusedUrl(ILogger logger, string purpose, string origin);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbound queue is full; {Purpose} dropped.")]
    private static partial void LogQueueFull(ILogger logger, string purpose);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbound {Purpose} to {Host} answered {Status}.")]
    private static partial void LogRejected(ILogger logger, string purpose, string host, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbound {Purpose} to {Host} failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string purpose, string host);
}
