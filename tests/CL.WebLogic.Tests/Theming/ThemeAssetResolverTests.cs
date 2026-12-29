using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Theming.Services;

namespace CL.WebLogic.Tests.Theming;

public sealed class ThemeAssetResolverTests
{
    [Theory]
    [InlineData("site.css")]
    [InlineData("img/logo.png")]
    [InlineData("vendor/bootstrap/bootstrap.min.css")]
    public void SafePaths_AreAccepted(string path) => Assert.True(ThemeAssetResolver.IsSafeRelativePath(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../templates/home.html")]
    [InlineData("img/../../secret")]
    [InlineData("./site.css")]
    [InlineData(".git/config")]
    [InlineData("img/.env")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("img\\logo.png")]
    [InlineData("site.css:stream")]
    [InlineData("img//logo.png")]
    [InlineData("site.css.")]
    [InlineData("site.css ")]
    [InlineData("a\u0000b.css")]
    public void UnsafePaths_AreRejected(string? path) => Assert.False(ThemeAssetResolver.IsSafeRelativePath(path));

    [Fact]
    public void Cached_content_is_bounded_by_total_bytes()
    {
        var root = Directory.CreateTempSubdirectory("wl-assets-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            var resolver = new ThemeAssetResolver(new TestRoot(root), new WebLogicConfigHolder(new WebLogicConfig())) { ByteLimit = 10_000 };
            FileInfo Write(string name, int size)
            {
                var path = Path.Combine(root, "assets", name);
                File.WriteAllBytes(path, new byte[size]);
                return new FileInfo(path);
            }

            Assert.NotNull(resolver.GetSmallFileContent(Write("a.css", 4_000)));
            Assert.NotNull(resolver.GetSmallFileContent(Write("b.css", 4_000)));
            Assert.Equal(8_000, resolver.CachedBytes);

            var changed = Write("a.css", 5_000); // replaced, not added twice
            Assert.NotNull(resolver.GetSmallFileContent(changed));
            Assert.Equal(9_000, resolver.CachedBytes);

            // Over the bound: older entries make room, but not all of them are dropped (M12).
            Assert.NotNull(resolver.GetSmallFileContent(Write("c.css", 3_000)));
            Assert.InRange(resolver.CachedBytes, 7_000, 10_000);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_path_must_match_the_file_name_case_on_every_platform() // M12
    {
        var root = Directory.CreateTempSubdirectory("wl-assets-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets", "img"));
            File.WriteAllText(Path.Combine(root, "assets", "app.js"), "x");
            File.WriteAllText(Path.Combine(root, "assets", "img", "Logo.svg"), "<svg/>");
            var resolver = new ThemeAssetResolver(new TestRoot(root), new WebLogicConfigHolder(new WebLogicConfig()));

            Assert.True(resolver.TryResolve("app.js", out var app));
            Assert.Equal("app.js", app.Name);
            Assert.True(resolver.TryResolve("img/Logo.svg", out _));
            Assert.False(resolver.TryResolve("APP.js", out _));
            Assert.False(resolver.TryResolve("app.JS", out _));
            Assert.False(resolver.TryResolve("IMG/Logo.svg", out _));
            Assert.False(resolver.TryResolve("img/logo.svg", out _));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_full_content_cache_keeps_most_entries() // M12
    {
        var root = Directory.CreateTempSubdirectory("wl-assets-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            var resolver = new ThemeAssetResolver(new TestRoot(root), new WebLogicConfigHolder(new WebLogicConfig())) { ByteLimit = 100_000 };
            for (var i = 0; i < 20; i++)
            {
                var path = Path.Combine(root, "assets", "f" + i + ".css");
                File.WriteAllBytes(path, new byte[6_000]);
                Assert.NotNull(resolver.GetSmallFileContent(new FileInfo(path)));
                Assert.InRange(resolver.CachedBytes, 6_000, 100_000);
            }
            // Clearing everything at the bound would leave one file; making room keeps well over half the budget.
            Assert.True(resolver.CachedBytes >= 50_000, resolver.CachedBytes + " bytes kept");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_UI_kit_sized_stylesheet_is_compressed_and_a_sync_drops_it()
    {
        var root = Directory.CreateTempSubdirectory("wl-assets-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            var path = Path.Combine(root, "assets", "kit.css");
            File.WriteAllText(path, string.Concat(Enumerable.Repeat(".a { color: red; }\n", 70_000))); // about 1.3 MB
            var resolver = new ThemeAssetResolver(new TestRoot(root), new WebLogicConfigHolder(new WebLogicConfig()));

            Assert.NotNull(resolver.GetCompressedContent(new FileInfo(path), "br"));
            Assert.True(resolver.CachedBytes > 1_000_000);

            resolver.Invalidate();
            Assert.Equal(0, resolver.CachedBytes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed record TestRoot(string RootPath) : IWebThemeRoot;
}
