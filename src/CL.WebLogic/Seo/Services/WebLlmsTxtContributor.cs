using System.Globalization;
using System.Text;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Seo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Seo.Services;

/// <summary>Serves <c>/llms.txt</c> (registered by <c>web.AddLlmsTxt(...)</c>).</summary>
public sealed class WebLlmsTxtContributor : IWebContributor
{
    private readonly WebLlmsTxtOptions _options;
    private readonly WebLogicConfigHolder _config;
    private readonly WebMarkdownRoutes _markdown;
    private readonly IServiceProvider _services;

    /// <summary>Creates the contributor.</summary>
    public WebLlmsTxtContributor(WebLlmsTxtOptions options, WebLogicConfigHolder config, WebMarkdownRoutes markdown, IServiceProvider services)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _markdown = markdown ?? throw new ArgumentNullException(nameof(markdown));
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    /// <summary>Descriptor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = "weblogic.llms",
        Name = "llms.txt",
        Kind = "System",
        Description = "Serves /llms.txt for AI agents."
    };

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Map(WebRouteKind.Api, "/llms.txt", async (_, ct) =>
            {
                var text = await BuildAsync(ct).ConfigureAwait(false);
                return WebResult.Bytes(Encoding.UTF8.GetBytes(text), "text/markdown; charset=utf-8")
                    .WithHeader("Cache-Control", _options.CacheSeconds == 0 ? "no-cache" : "public, max-age=" + _options.CacheSeconds.ToString(CultureInfo.InvariantCulture));
            }, "GET")
            .AllowAnonymous()
            .ExcludeFromOpenApi()
            .WithName("weblogic.llms")
            .WithDescription("llms.txt");
        return Task.CompletedTask;
    }

    /// <summary>The file's content.</summary>
    public async Task<string> BuildAsync(CancellationToken cancellationToken)
    {
        var config = _config.Current;
        var baseUrl = config.PublicBaseUrl.Trim().TrimEnd('/');
        var text = new StringBuilder();
        text.Append("# ").Append(Line(_options.Title ?? config.SiteName)).Append("\n\n");
        if (!string.IsNullOrWhiteSpace(_options.Summary))
            text.Append("> ").Append(Line(_options.Summary)).Append("\n\n");
        if (!string.IsNullOrWhiteSpace(_options.Details))
            text.Append(_options.Details.Replace("\r\n", "\n", StringComparison.Ordinal).Trim()).Append("\n\n");

        if (_options.IncludeSitemapPages && _services.GetService<WebSitemapService>() is { } sitemap)
        {
            var pages = await sitemap.GetEntriesAsync(_options.MaxPages, cancellationToken).ConfigureAwait(false);
            if (pages.Count > 0)
                AppendSection(text, _options.PagesHeading, pages, baseUrl, markdownLinks: true);
        }
        foreach (var (heading, links) in _options.Sections)
            AppendSection(text, heading, [.. links], baseUrl, markdownLinks: false);
        return text.ToString().TrimEnd('\n') + "\n";
    }

    private void AppendSection(StringBuilder text, string heading, IReadOnlyList<WebSitemapEntry> links, string baseUrl, bool markdownLinks)
    {
        text.Append("## ").Append(Line(heading)).Append("\n\n");
        foreach (var link in links)
        {
            var path = link.Path;
            var local = path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal);
            var target = local && markdownLinks && _markdown.IsMarkdown(path.Split('?')[0]) ? WebMarkdownRoutes.MarkdownPath(path.Split('?')[0]) : path;
            var url = local ? baseUrl + target : target;
            // Titles and descriptions come from page content: escaped so they stay text (no links, images or HTML).
            text.Append("- [").Append(WebMarkdownEscaper.Inline(Line(link.Title ?? path))).Append("](").Append(url.Replace(" ", "%20", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal)).Append(')');
            if (!string.IsNullOrWhiteSpace(link.Description))
                text.Append(": ").Append(WebMarkdownEscaper.Inline(Line(link.Description)));
            text.Append('\n');
        }
        text.Append('\n');
    }

    private static string Line(string value) => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
