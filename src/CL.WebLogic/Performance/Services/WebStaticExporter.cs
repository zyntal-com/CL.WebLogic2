using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Performance.Models;

namespace CL.WebLogic.Performance.Services;

/// <summary>
/// Pre-renders public pages of a running site to static files for a static host or CDN. Each page is fetched
/// anonymously; its nonces are removed and its Content-Security-Policy is rewritten to allow exactly the page's inline
/// scripts and styles by SHA-256 hash (and same-site files by <c>'self'</c>), so no per-request value is baked into
/// the files. The security headers go into <c>_headers</c> (Netlify / Cloudflare Pages format) and <c>headers.json</c>
/// (path → headers, for other hosts and CDN rules). Same-site files the pages use (stylesheets, scripts, images,
/// fonts, files a stylesheet references, the speculation rules) are copied too. Pages that are personal or not
/// cacheable (they set a cookie, carry a CSRF token, or say <c>private</c> / <c>no-store</c>) are refused.
/// </summary>
public static partial class WebStaticExporter
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    private static readonly string[] CopiedHeaders =
    [
        "Content-Security-Policy", "Content-Security-Policy-Report-Only", "Referrer-Policy", "Permissions-Policy",
        "Cross-Origin-Opener-Policy", "Cross-Origin-Resource-Policy", "X-Content-Type-Options", "X-Frame-Options",
        "Strict-Transport-Security", "Speculation-Rules", "Link", "Reporting-Endpoints", "Content-Language", "X-Robots-Tag"
    ];

    /// <summary>Most files copied besides pages.</summary>
    public const int MaxAssets = 5000;

    /// <summary>
    /// Exports <paramref name="paths"/> (site paths such as <c>/</c> or <c>/about</c>) from the site
    /// <paramref name="client"/> points at (its <c>BaseAddress</c>) into <paramref name="outputFolder"/>.
    /// </summary>
    public static async Task<WebStaticExportResult> ExportAsync(HttpClient client, IEnumerable<string> paths, string outputFolder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        if (client.BaseAddress is null)
            throw new ArgumentException("The client needs a BaseAddress (the site to export).", nameof(client));

        var root = Path.GetFullPath(outputFolder);
        Directory.CreateDirectory(root);
        var result = new WebStaticExportResult();
        var manifest = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        var assets = new Queue<string>();
        var seenAssets = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (!IsSitePath(path))
            {
                result.Skipped[path] = "not a site path";
                continue;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (RefusalFor(response) is { } reason)
            {
                result.Skipped[path] = reason;
                continue;
            }

            var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var csp = Header(response, "Content-Security-Policy");
            var nonce = csp is null ? null : NonceSource().Match(csp) is { Success: true } m ? m.Groups[1].Value : null;

            // Hashed before the nonces go: only the blocks the server authorised are allowed in the static copy.
            var headers = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in CopiedHeaders)
            {
                if (Header(response, name) is not { } value)
                    continue;
                headers[name] = name.StartsWith("Content-Security-Policy", StringComparison.Ordinal) ? HashPolicy(value, html, nonce) : value;
            }
            manifest[path] = headers;
            if (nonce is not null)
                html = html.Replace(" nonce=\"" + nonce + "\"", "", StringComparison.Ordinal);

            if (!await TryWriteAsync(root, PageFile(path), Encoding.UTF8.GetBytes(html), cancellationToken).ConfigureAwait(false))
            {
                manifest.Remove(path);
                result.Skipped[path] = "not a safe file path";
                continue;
            }
            result.Pages.Add(path);

            foreach (var url in Urls(html, path).Concat(HeaderUrls(headers)))
            {
                if (seenAssets.Add(url))
                    assets.Enqueue(url);
            }
        }

        while (assets.TryDequeue(out var url) && result.Assets.Count < MaxAssets)
        {
            var path = url.Split('?', '#')[0];
            if (!IsSitePath(path))
            {
                result.Skipped[url] = "not a site path";
                continue;
            }
            if (!Path.HasExtension(path) || result.Assets.Contains(path))
                continue;
            using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (RefusalFor(response, page: false) is { } reason)
            {
                result.Skipped[url] = reason;
                continue;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (!await TryWriteAsync(root, path.TrimStart('/'), bytes, cancellationToken).ConfigureAwait(false))
            {
                result.Skipped[url] = "not a safe file path";
                continue;
            }
            result.Assets.Add(path);
            if (path.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var nested in CssUrls(Encoding.UTF8.GetString(bytes), path))
                {
                    if (seenAssets.Add(nested))
                        assets.Enqueue(nested);
                }
            }
        }

        var lines = new StringBuilder();
        foreach (var (path, headers) in manifest)
        {
            lines.Append(path).Append('\n');
            foreach (var (name, value) in headers)
                lines.Append("  ").Append(name).Append(": ").Append(value).Append('\n');
        }
        await File.WriteAllBytesAsync(Path.Combine(root, "_headers"), Encoding.UTF8.GetBytes(lines.ToString()), cancellationToken).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(root, "headers.json"), JsonSerializer.SerializeToUtf8Bytes(manifest, IndentedJson), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Rewrites a policy for a static copy of <paramref name="html"/>: nonces become the SHA-256 hashes of the page's
    /// inline scripts (in <c>script-src</c>) and styles (in <c>style-src</c>), and <c>'strict-dynamic'</c> is dropped so
    /// same-site script files are allowed by <c>'self'</c>.
    /// </summary>
    public static string HashPolicy(string policy, string html) => HashPolicy(policy, html, nonce: null);

    /// <summary>
    /// Like <see cref="HashPolicy(string, string)"/>, but when <paramref name="nonce"/> is given only the inline blocks
    /// that carry it are hashed: a <c>&lt;script&gt;</c> the server did not authorise (inside a comment, a textarea, or
    /// injected) stays blocked in the static copy as it was on the live page.
    /// </summary>
    public static string HashPolicy(string policy, string html, string? nonce)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(html);
        var scripts = InlineHashes(InlineScript(), html, skipWithSource: true, nonce);
        var styles = InlineHashes(InlineStyle(), html, skipWithSource: false, nonce);
        var directives = policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(directive =>
        {
            var parts = directive.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var hashes = parts[0] switch
            {
                "script-src" or "script-src-elem" => scripts,
                "style-src" or "style-src-elem" => styles,
                _ => null
            };
            if (!parts.Skip(1).Any(p => p.StartsWith("'nonce-", StringComparison.Ordinal)))
                return directive;
            parts.RemoveAll(p => p.StartsWith("'nonce-", StringComparison.Ordinal) || (hashes == scripts && p == "'strict-dynamic'"));
            parts.AddRange(hashes ?? []);
            return string.Join(' ', parts);
        });
        return string.Join("; ", directives);
    }

    private static List<string> InlineHashes(Regex element, string html, bool skipWithSource, string? nonce) =>
        [.. element.Matches(html)
            .Where(m => !skipWithSource || !SourceAttribute().IsMatch(m.Groups["attrs"].Value))
            .Where(m => nonce is null || m.Groups["attrs"].Value.Contains(" nonce=\"" + nonce + "\"", StringComparison.Ordinal))
            .Select(m => "'sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(m.Groups["body"].Value))) + "'")
            .Distinct(StringComparer.Ordinal)];

    private static string? RefusalFor(HttpResponseMessage response, bool page = true)
    {
        if ((int)response.StatusCode != 200)
            return "status " + (int)response.StatusCode;
        if (response.Headers.Contains("Set-Cookie"))
            return "sets a cookie (personal)";
        var cacheControl = response.Headers.CacheControl;
        if (cacheControl is not null && (cacheControl.NoStore || cacheControl.Private))
            return "not cacheable (" + cacheControl + ")";
        if (page && response.Content.Headers.ContentType?.MediaType != "text/html")
            return "not HTML";
        return null;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(", ", values)
            : null;

    // Checked as sent and as decoded (the form written to disk): %2e%2e, %5c and %3A are refused like their plain forms.
    private static bool IsSitePath(string path) => IsSafePath(path) && IsSafePath(Uri.UnescapeDataString(path));

    private static bool IsSafePath(string path) =>
        path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\', StringComparison.Ordinal)
        && !path.Split('/').Any(s => s is "." or ".." || s.StartsWith('.')) && !path.Any(c => char.IsControl(c) || c is '?' or '#' or ':');

    private static string PageFile(string path) =>
        path == "/" ? "index.html"
        : path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ? path.TrimStart('/')
        : path.Trim('/') + "/index.html";

    // False (nothing written) when the decoded path would leave the export folder or is not a valid file name here, so
    // one odd URL in user content is skipped instead of aborting the export.
    private static async Task<bool> TryWriteAsync(string root, string relative, byte[] bytes, CancellationToken cancellationToken)
    {
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(relative)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, bytes, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // Same-site src/href values that name a file (pages are only exported when listed).
    private static IEnumerable<string> Urls(string html, string pagePath) =>
        AttributeUrl().Matches(html).Select(m => System.Net.WebUtility.HtmlDecode(m.Groups["url"].Value))
            .Select(u => Resolve(u, pagePath)).OfType<string>()
            .Where(u => Path.HasExtension(u.Split('?', '#')[0]) && !u.Split('?', '#')[0].EndsWith(".html", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> CssUrls(string css, string cssPath) =>
        CssUrl().Matches(css).Select(m => Resolve(m.Groups["url"].Value.Trim('"', '\''), cssPath)).OfType<string>();

    private static IEnumerable<string> HeaderUrls(SortedDictionary<string, string> headers)
    {
        if (headers.TryGetValue("Speculation-Rules", out var rules))
            yield return rules.Trim('"');
        if (headers.TryGetValue("Link", out var links))
        {
            foreach (Match m in LinkUrl().Matches(links))
                yield return m.Groups["url"].Value;
        }
    }

    private static string? Resolve(string url, string basePath)
    {
        if (url.Length == 0 || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith('#'))
            return null;
        if (url.StartsWith("//", StringComparison.Ordinal) || url.Contains("://", StringComparison.Ordinal))
            return null;
        if (url.StartsWith('/'))
            return url;
        var resolved = new Uri(new Uri("http://site" + basePath), url);
        return resolved.PathAndQuery;
    }

    [GeneratedRegex("'nonce-([^']+)'")]
    private static partial Regex NonceSource();

    [GeneratedRegex(@"<script(?<attrs>(?:\s[^>]*)?)>(?<body>.*?)</script\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();

    [GeneratedRegex(@"<style(?<attrs>(?:\s[^>]*)?)>(?<body>.*?)</style\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex InlineStyle();

    [GeneratedRegex(@"\ssrc\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex SourceAttribute();

    [GeneratedRegex(@"\s(?:src|href)\s*=\s*""(?<url>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AttributeUrl();

    [GeneratedRegex(@"url\(\s*(?<url>[^)]+?)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex CssUrl();

    [GeneratedRegex(@"<(?<url>/[^>]+)>")]
    private static partial Regex LinkUrl();
}
