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

            Assert.NotNull(resolver.GetSmallFileContent(Write("c.css", 3_000))); // over the bound: the cache starts over
            Assert.Equal(3_000, resolver.CachedBytes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed record TestRoot(string RootPath) : IWebThemeRoot;
}
