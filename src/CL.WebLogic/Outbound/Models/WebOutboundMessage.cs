namespace CL.WebLogic.Outbound.Models;

/// <summary>One server-to-server POST for <c>IWebOutboundSender</c>.</summary>
public sealed record WebOutboundMessage
{
    /// <summary>The https URL to POST to.</summary>
    public required Uri Url { get; init; }

    /// <summary>The body.</summary>
    public required byte[] Body { get; init; }

    /// <summary>The body's content type.</summary>
    public string ContentType { get; init; } = "application/json";

    /// <summary>Extra request headers (signatures and the like).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>What the message is, for logs (<c>backchannel-logout</c>, <c>webhook:order.paid</c>).</summary>
    public string Purpose { get; init; } = "outbound";
}
