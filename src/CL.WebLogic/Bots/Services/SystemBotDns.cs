using System.Net;
using System.Net.Sockets;

namespace CL.WebLogic.Bots.Services;

/// <summary><see cref="IWebBotDns"/> through the operating system's resolver.</summary>
public sealed class SystemBotDns : IWebBotDns
{
    /// <inheritdoc/>
    public async Task<string?> ReverseAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            var entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken).ConfigureAwait(false);
            return string.IsNullOrEmpty(entry.HostName) || entry.HostName == address.ToString() ? null : entry.HostName;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<IPAddress[]> ForwardAsync(string host, CancellationToken cancellationToken)
    {
        try
        {
            return await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return [];
        }
    }
}
