using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Cms.Events;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Outbound.Services;
using CL.WebLogic.Seo.Services;

namespace CL.WebLogic.Cms.Services;

/// <summary>
/// What a content change sets off: cache tags (and so CDN purges) for the entry, its type, the sitemap and
/// llms.txt; IndexNow for changed public URLs (batched by the IndexNow service); the
/// <see cref="WebCmsEntryChangedEvent"/>; and signed webhooks through the shared outbound sender.
/// </summary>
public sealed class WebCmsPublisher
{
    /// <summary>Tag of every CMS response.</summary>
    public const string AllTag = "cms";

    /// <summary>Tag of the sitemap and llms.txt responses.</summary>
    public const string SitemapTag = "sitemap";

    private readonly WebCmsOptions _options;
    private readonly IWebCacheInvalidator _cache;
    private readonly IWebIndexNow? _indexNow;
    private readonly IWebOutboundSender _sender;
    private readonly IWebLogicContext _context;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;

    /// <summary>Creates the publisher.</summary>
    public WebCmsPublisher(WebCmsOptions options, IWebCacheInvalidator cache, IEnumerable<IWebIndexNow> indexNow, IWebOutboundSender sender,
        IWebLogicContext context, WebLogicConfigHolder config, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _indexNow = (indexNow ?? []).FirstOrDefault();
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The cache tag of one entry.</summary>
    public static string EntryTag(string id) => "cms:entry:" + id;

    /// <summary>The cache tag of a type's listings.</summary>
    public static string TypeTag(string type) => "cms:type:" + type;

    /// <summary>The public path of <paramref name="entry"/>.</summary>
    public string PathOf(WebCmsEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return _options.FindType(entry.Type) is { } type ? PathOf(type, entry.Slug) : "/" + entry.Slug;
    }

    /// <summary>The public path of <paramref name="slug"/> in <paramref name="type"/>.</summary>
    public static string PathOf(WebCmsType type, string slug)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.PathPrefix + "/" + slug;
    }

    internal async Task ChangedAsync(WebCmsEntry entry, string change, IReadOnlyList<string> publicPaths, CancellationToken cancellationToken)
    {
        if (change != "saved")
            await _cache.EvictTagsAsync([AllTag, EntryTag(entry.Id), TypeTag(entry.Type), SitemapTag], cancellationToken).ConfigureAwait(false);
        if (publicPaths.Count > 0 && (_options.FindType(entry.Type)?.InSitemap ?? false))
            _indexNow?.Submit(publicPaths);
        _context.Events.Publish(new WebCmsEntryChangedEvent(entry.TenantId, entry.Id, entry.Type, entry.Slug, change));
        SendWebhooks(entry, change);
    }

    private void SendWebhooks(WebCmsEntry entry, string change)
    {
        if (_options.Webhooks.Count == 0)
            return;
        var baseUrl = _config.Current.PublicBaseUrl.Trim().TrimEnd('/');
        var body = new JsonObject
        {
            ["event"] = "cms.entry." + change,
            ["tenant"] = entry.TenantId,
            ["id"] = entry.Id,
            ["type"] = entry.Type,
            ["slug"] = entry.Slug,
            ["url"] = baseUrl + PathOf(entry),
            ["status"] = entry.Status.ToString().ToLowerInvariant(),
            ["revision"] = entry.PublishedRevision ?? entry.LatestRevision,
            ["at"] = _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)
        }.ToJsonString();
        var timestamp = _time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        foreach (var hook in _options.Webhooks.Where(h => h.Events.Count == 0 || h.Events.Contains(change)))
        {
            var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(hook.Secret), Encoding.UTF8.GetBytes(timestamp + "." + body)));
            _sender.Enqueue(new WebOutboundMessage
            {
                Url = new Uri(hook.Url),
                Body = Encoding.UTF8.GetBytes(body),
                ContentType = "application/json",
                Headers = new Dictionary<string, string>
                {
                    ["WebLogic-Event"] = "cms.entry." + change,
                    ["WebLogic-Signature"] = "t=" + timestamp + ",v1=" + signature
                },
                Purpose = "webhook:cms.entry." + change
            });
        }
    }
}
