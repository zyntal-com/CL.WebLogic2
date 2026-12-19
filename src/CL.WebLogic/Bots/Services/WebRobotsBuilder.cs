using System.Text;
using System.Text.RegularExpressions;
using CL.WebLogic.Bots.Models;
using CL.WebLogic.Configuration.Models;

namespace CL.WebLogic.Bots.Services;

/// <summary>
/// Builds robots.txt: one <c>Disallow: /</c> group per disallowed crawler category (<c>bots.aiTraining</c>,
/// <c>bots.aiSearch</c>, <c>bots.aiUserFetch</c>, with the tokens of the bot catalog), then the site's own text, an
/// optional <c>Content-Signal</c> line in the <c>User-agent: *</c> group, and the <c>Sitemap:</c> line. Nothing is
/// added to <c>Disallow</c> automatically: listing private paths would only advertise them (protected pages get
/// <c>X-Robots-Tag: noindex</c> instead).
/// </summary>
public static partial class WebRobotsBuilder
{
    /// <summary>Builds the file.</summary>
    public static string Build(string siteText, BotsConfig bots, WebBotCatalog catalog, string? sitemapUrl)
    {
        ArgumentNullException.ThrowIfNull(siteText);
        ArgumentNullException.ThrowIfNull(bots);
        ArgumentNullException.ThrowIfNull(catalog);

        var text = new StringBuilder();
        foreach (var (category, setting, label) in new[]
        {
            (WebBotCategory.AiTraining, bots.AiTraining, "AI training crawlers (bots.aiTraining)"),
            (WebBotCategory.AiSearch, bots.AiSearch, "AI search crawlers (bots.aiSearch)"),
            (WebBotCategory.AiUser, bots.AiUserFetch, "AI assistants fetching for a person (bots.aiUserFetch)")
        })
        {
            var tokens = catalog.Bots.Where(b => b.Category == category).Select(b => b.RobotsToken).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (setting != "disallow" || tokens.Count == 0)
                continue;
            text.Append("# ").Append(label).Append(": disallowed\n");
            foreach (var token in tokens)
                text.Append("User-agent: ").Append(token).Append('\n');
            text.Append("Disallow: /\n\n");
        }

        var site = siteText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (site.Length > 0 && site[^1] != '\n')
            site += "\n";
        if (bots.ContentSignals)
        {
            var signal = "Content-Signal: search=yes, ai-input=" + YesNo(bots.AiSearch == "allow" && bots.AiUserFetch == "allow")
                + ", ai-train=" + YesNo(bots.AiTraining == "allow") + "\n";
            var everyone = EveryoneGroup().Match(site);
            site = everyone.Success
                ? site.Insert(everyone.Index + everyone.Length, signal)
                : site + (site.Length > 0 ? "\n" : "") + "User-agent: *\n" + signal + "Allow: /\n";
        }
        text.Append(site);
        if (sitemapUrl is not null)
            text.Append("\nSitemap: ").Append(sitemapUrl).Append('\n');
        return text.ToString();
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    [GeneratedRegex(@"^User-agent:[ \t]*\*[ \t]*\n", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex EveryoneGroup();
}
