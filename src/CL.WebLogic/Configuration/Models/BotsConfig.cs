using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>Crawlers and AI agents: robots.txt presets, crawler verification and their rate limit.</summary>
public sealed class BotsConfig
{
    /// <summary>AI training crawlers (GPTBot, ClaudeBot, Google-Extended, CCBot…) in robots.txt: <c>allow</c> or <c>disallow</c>.</summary>
    [ConfigField(Label = "AI Training", Description = "allow or disallow crawlers that collect content to train AI models.", Group = "Bots", Order = 1)]
    public string AiTraining { get; set; } = "allow";

    /// <summary>AI search crawlers (OAI-SearchBot, PerplexityBot…) in robots.txt: <c>allow</c> or <c>disallow</c>.</summary>
    [ConfigField(Label = "AI Search", Description = "allow or disallow crawlers that index for AI search answers.", Group = "Bots", Order = 2)]
    public string AiSearch { get; set; } = "allow";

    /// <summary>Fetches for a person using an AI assistant (ChatGPT-User, Claude-User…) in robots.txt: <c>allow</c> or <c>disallow</c>.</summary>
    [ConfigField(Label = "AI User Fetches", Description = "allow or disallow fetches an AI assistant makes for a person.", Group = "Bots", Order = 3)]
    public string AiUserFetch { get; set; } = "allow";

    /// <summary>Adds a <c>Content-Signal</c> line (search, ai-input, ai-train) derived from the settings above to robots.txt.</summary>
    [ConfigField(Label = "Content Signals", Group = "Bots", Order = 4)]
    public bool ContentSignals { get; set; }

    /// <summary>Checks that requests naming a known crawler come from its operator (published IP ranges, then reverse DNS).</summary>
    [ConfigField(Label = "Verify Crawlers", Group = "Bots", Order = 5)]
    public bool Verify { get; set; } = true;

    /// <summary>Answers 403 to requests from public addresses whose crawler User-Agent proved fake.</summary>
    [ConfigField(Label = "Refuse Fake Crawlers", Group = "Bots", Order = 6)]
    public bool RefuseFakeCrawlers { get; set; } = true;

    /// <summary>Requests per minute for each verified crawler (one bucket per crawler, instead of the per-IP limit); 0 = the per-IP limit.</summary>
    [ConfigField(Label = "Verified Crawler Rate", Min = 0, Max = 100000, Group = "Bots", Order = 7)]
    public int VerifiedPermitsPerMinute { get; set; } = 600;

    /// <summary>A bot catalog file replacing the built-in one (same format as <c>Bots/Data/bots.json</c>); empty = built in.</summary>
    [ConfigField(Label = "Catalog Path", Group = "Bots", Order = 8, Collapsed = true, RequiresRestart = true)]
    public string CatalogPath { get; set; } = "";

    /// <summary>Hours between downloads of the crawlers' published IP ranges (only fetched once a crawler visits).</summary>
    [ConfigField(Label = "Range Refresh (h)", Min = 1, Max = 168, Group = "Bots", Order = 9, Collapsed = true)]
    public int RangeRefreshHours { get; set; } = 24;

    /// <summary>Most milliseconds a reverse DNS check may take before the request is treated as unverified.</summary>
    [ConfigField(Label = "DNS Timeout (ms)", Min = 100, Max = 10000, Group = "Bots", Order = 10, Collapsed = true)]
    public int DnsTimeoutMilliseconds { get; set; } = 1500;

    /// <summary>Most reverse DNS checks running at once; requests over it are treated as unverified.</summary>
    [ConfigField(Label = "Concurrent DNS Checks", Min = 1, Max = 256, Group = "Bots", Order = 11, Collapsed = true)]
    public int MaxConcurrentDnsChecks { get; set; } = 8;

    /// <summary>Serves a page's Markdown version (routes with <c>WithMarkdown()</c>) to requests that prefer <c>Accept: text/markdown</c>.</summary>
    [ConfigField(Label = "Markdown on Accept", Group = "Bots", Order = 12)]
    public bool MarkdownForAcceptHeader { get; set; }
}
