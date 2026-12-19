using CL.WebLogic.Outbound.Models;

namespace CL.WebLogic.Outbound.Services;

/// <summary>
/// Sends server-to-server notifications to URLs that come from configuration or users (back-channel logout,
/// webhooks): https only, and never to loopback, private, link-local or cloud-metadata addresses (checked on the
/// resolved address at connect time, so DNS rebinding cannot get around it).
/// </summary>
public interface IWebOutboundSender
{
    /// <summary>Queues a message, retried in the background; false when the URL is refused or the queue is full.</summary>
    bool Enqueue(WebOutboundMessage message);

    /// <summary>Sends once now; true on a 2xx answer.</summary>
    Task<bool> SendAsync(WebOutboundMessage message, CancellationToken cancellationToken);
}
