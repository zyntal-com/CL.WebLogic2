using System.Net;

namespace CL.WebLogic.Bots.Services;

/// <summary>DNS lookups for crawler verification (replaceable in tests).</summary>
public interface IWebBotDns
{
    /// <summary>The PTR host name of <paramref name="address"/>, or null when it has none.</summary>
    Task<string?> ReverseAsync(IPAddress address, CancellationToken cancellationToken);

    /// <summary>The addresses <paramref name="host"/> resolves to (empty when none).</summary>
    Task<IPAddress[]> ForwardAsync(string host, CancellationToken cancellationToken);
}
