namespace CL.WebLogic.Bots.Models;

/// <summary>One crawler of the bot catalog.</summary>
public sealed record WebBotDefinition
{
    /// <summary>Name (unique in the catalog).</summary>
    public required string Name { get; init; }

    /// <summary>What the crawler does.</summary>
    public WebBotCategory Category { get; init; }

    /// <summary>Text its <c>User-Agent</c> contains (case-insensitive); null for robots.txt-only tokens such as Google-Extended.</summary>
    public string? UserAgent { get; init; }

    /// <summary>The <c>User-agent:</c> token for robots.txt.</summary>
    public required string RobotsToken { get; init; }

    /// <summary>URLs of the operator's published IP ranges (JSON with <c>ipv4Prefix</c>/<c>ipv6Prefix</c> values).</summary>
    public IReadOnlyList<string> IpRanges { get; init; } = [];

    /// <summary>Host name suffixes its addresses resolve to (forward-confirmed reverse DNS).</summary>
    public IReadOnlyList<string> ReverseDns { get; init; } = [];

    /// <summary>True when an address can be checked (ranges or reverse DNS).</summary>
    public bool CanVerify => IpRanges.Count > 0 || ReverseDns.Count > 0;
}
