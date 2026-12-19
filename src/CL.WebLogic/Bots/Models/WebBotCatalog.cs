using System.Text.Json;

namespace CL.WebLogic.Bots.Models;

/// <summary>
/// The known crawlers: the built-in data file (<c>Bots/Data/bots.json</c>, updated with WebLogic releases) or the file
/// at <c>bots.catalogPath</c> in the same format.
/// </summary>
public sealed class WebBotCatalog
{
    /// <summary>Creates a catalog.</summary>
    public WebBotCatalog(IReadOnlyList<WebBotDefinition> bots, string version)
    {
        ArgumentNullException.ThrowIfNull(bots);
        Bots = bots;
        Version = version ?? "";
        // Longest User-Agent text first, so "Googlebot-Image"-style variants and "ChatGPT-User" vs "GPTBot" match precisely.
        _byUserAgent = [.. bots.Where(b => !string.IsNullOrEmpty(b.UserAgent)).OrderByDescending(b => b.UserAgent!.Length)];
    }

    private readonly WebBotDefinition[] _byUserAgent;

    /// <summary>All crawlers.</summary>
    public IReadOnlyList<WebBotDefinition> Bots { get; }

    /// <summary>The data file's version.</summary>
    public string Version { get; }

    /// <summary>The crawler a User-Agent names, or null.</summary>
    public WebBotDefinition? Match(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
            return null;
        foreach (var bot in _byUserAgent)
        {
            if (userAgent.Contains(bot.UserAgent!, StringComparison.OrdinalIgnoreCase))
                return bot;
        }
        return null;
    }

    /// <summary>The built-in catalog.</summary>
    public static WebBotCatalog BuiltIn()
    {
        using var stream = typeof(WebBotCatalog).Assembly.GetManifestResourceStream("CL.WebLogic.Bots.bots.json")
            ?? throw new InvalidOperationException("The built-in bot catalog is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Parses a catalog file; throws <see cref="InvalidDataException"/> when it is malformed.</summary>
    public static WebBotCatalog Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            var bots = new List<WebBotDefinition>();
            foreach (var item in root.GetProperty("bots").EnumerateArray())
            {
                var name = item.GetProperty("name").GetString();
                var token = item.TryGetProperty("robotsToken", out var t) ? t.GetString() : name;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(token) || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ':' or '#'))
                    throw new InvalidDataException($"Bot '{name}' needs a name and a robots token without spaces, ':' or '#'.");
                var ranges = Strings(item, "ipRanges");
                if (ranges.Any(u => !Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
                    throw new InvalidDataException($"Bot '{name}': ipRanges must be https URLs.");
                bots.Add(new WebBotDefinition
                {
                    Name = name,
                    RobotsToken = token,
                    Category = Category(item.TryGetProperty("category", out var c) ? c.GetString() : null, name),
                    UserAgent = item.TryGetProperty("userAgent", out var ua) && ua.GetString() is { Length: > 0 } agent ? agent : null,
                    IpRanges = ranges,
                    ReverseDns = [.. Strings(item, "reverseDns").Select(s => s.Trim('.').ToLowerInvariant())]
                });
            }
            if (bots.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
                throw new InvalidDataException($"Bot '{duplicate.Key}' is listed twice.");
            return new WebBotCatalog(bots, root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("The bot catalog is not valid: " + ex.Message, ex);
        }
    }

    private static string[] Strings(JsonElement item, string name) =>
        item.TryGetProperty(name, out var array) ? [.. array.EnumerateArray().Select(e => e.GetString()).OfType<string>()] : [];

    private static WebBotCategory Category(string? value, string name) => value switch
    {
        "search" => WebBotCategory.Search,
        "ai-search" => WebBotCategory.AiSearch,
        "ai-user" => WebBotCategory.AiUser,
        "ai-training" => WebBotCategory.AiTraining,
        "other" or null => WebBotCategory.Other,
        _ => throw new InvalidDataException($"Bot '{name}': unknown category '{value}' (search, ai-search, ai-user, ai-training, other).")
    };
}
