using System.Net;
using System.Text.Json;

namespace CL.WebLogic.Bots.Services;

/// <summary>
/// Downloads range files through the <c>weblogic-bots</c> HTTP client (10 s timeout, at most 2 MB) and reads every
/// <c>ipv4Prefix</c> / <c>ipv6Prefix</c> value in them (the format Google, Bing, OpenAI and Perplexity publish).
/// </summary>
public sealed class HttpBotRangeSource : IWebBotRangeSource
{
    /// <summary>Name of the HTTP client.</summary>
    public const string HttpClientName = "weblogic-bots";

    private const int MaxBytes = 2 * 1024 * 1024;

    private readonly IHttpClientFactory _clients;

    /// <summary>Creates the source.</summary>
    public HttpBotRangeSource(IHttpClientFactory clients) => _clients = clients ?? throw new ArgumentNullException(nameof(clients));

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IPNetwork>> FetchAsync(string url, CancellationToken cancellationToken)
    {
        var client = _clients.CreateClient(HttpClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxBytes)
            throw new InvalidDataException($"{url} is larger than {MaxBytes} bytes.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                throw new InvalidDataException($"{url} is larger than {MaxBytes} bytes.");
            buffer.Write(chunk, 0, read);
        }
        return Parse(buffer.ToArray());
    }

    // A crawler's range is public and narrow: "0.0.0.0/0" or a private range in a poisoned file would verify anyone.
    private static bool IsPlausible(IPNetwork network) =>
        network.PrefixLength >= (network.BaseAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 8 : 19)
        && Security.Services.WebNetworkPolicy.IsPublic(network.BaseAddress);

    /// <summary>Reads every <c>ipv4Prefix</c> / <c>ipv6Prefix</c> in a range file; private and very wide ranges are skipped.</summary>
    public static IReadOnlyList<IPNetwork> Parse(ReadOnlySpan<byte> json)
    {
        var networks = new List<IPNetwork>();
        var reader = new Utf8JsonReader(json);
        string? property = null;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
                property = reader.GetString();
            else if (reader.TokenType == JsonTokenType.String && property is "ipv4Prefix" or "ipv6Prefix"
                && IPNetwork.TryParse(reader.GetString(), out var network) && IsPlausible(network))
                networks.Add(network);
        }
        if (networks.Count == 0)
            throw new InvalidDataException("The range file lists no ipv4Prefix or ipv6Prefix.");
        return networks;
    }
}
