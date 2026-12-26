using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;

namespace CL.WebLogic.Tests.Configuration;

public sealed class WebLogicConfigTests
{
    [Fact]
    public void Removed_keys_are_named_with_their_file()
    {
#pragma warning disable CS0618 // the removed settings
        var errors = new WebLogicConfig { Forms = { Renderer = "a" }, Client = { UiAdapter = "b" } }.Validate().Errors;
#pragma warning restore CS0618
        Assert.Contains(errors, e => e.Contains("delete the key \"renderer\" from \"forms\" in Libraries/CL.WebLogic/config.weblogic.json"));
        Assert.Contains(errors, e => e.Contains("delete the key \"uiAdapter\" from \"client\" in Libraries/CL.WebLogic/config.weblogic.json"));

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ /* old */ "Forms": { "renderer": "a", }, "client": { "uiAdapter": null } }""");
            Assert.Equal(["forms.renderer"], RemovedSettings.Find(path));
            File.WriteAllText(path, "{ not json");
            Assert.Empty(RemovedSettings.Find(path));
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Empty(RemovedSettings.Find(path));
    }

    [Fact]
    public void Defaults_AreValid() =>
        Assert.True(new WebLogicConfig().Validate().IsValid);

    [Theory]
    [InlineData(nameof(FormsConfig.UploadPartBytes), 0)]
    [InlineData(nameof(FormsConfig.UploadPartBytes), 67108865)]
    [InlineData(nameof(FormsConfig.PartUploadLifetimeMinutes), 4)]
    [InlineData(nameof(FormsConfig.PartUploadIdleMinutes), 0)]
    [InlineData(nameof(FormsConfig.PartUploadMaxWaitingBytes), 0)]
    [InlineData(nameof(FormsConfig.PartUploadMaxWaitingBytesPerVisitor), -1)]
    [InlineData(nameof(FormsConfig.PartUploadMaxWaitingPerVisitor), 0)]
    public void Settings_of_uploads_in_parts_have_ranges(string name, int value)
    {
        var config = new WebLogicConfig();
        var property = typeof(FormsConfig).GetProperty(name)!;
        property.SetValue(config.Forms, Convert.ChangeType(value, property.PropertyType, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Contains($"Forms.{name} must be", Assert.Single(config.Validate().Errors), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ftp://example.com")]
    [InlineData("not a url")]
    [InlineData("/relative")]
    public void PublicBaseUrl_MustBeAbsoluteHttp(string value)
    {
        var result = new WebLogicConfig { PublicBaseUrl = value }.Validate();
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("https://cdn.example.com/theme/assets", true)]
    [InlineData("http://localhost:9000/bucket/assets/", true)]
    [InlineData("/assets", false)]
    [InlineData("ftp://cdn.example.com/assets", false)]
    [InlineData("https://cdn.example.com/assets?x=1", false)]
    [InlineData("https://user:pw@cdn.example.com/assets", false)]
    public void AssetsBaseUrl_MustBeAbsoluteHttpWithoutQuery(string value, bool valid) =>
        Assert.Equal(valid, new WebLogicConfig { Theme = new ThemeConfig { AssetsBaseUrl = value } }.Validate().IsValid);

    [Fact]
    public void AssetsOrigin_IsSchemeHostAndPort()
    {
        Assert.Equal("https://cdn.example.com", ThemeConfig.AssetsOrigin("https://cdn.example.com/theme/assets"));
        Assert.Equal("http://localhost:9000", ThemeConfig.AssetsOrigin("http://localhost:9000/b/assets"));
        Assert.Null(ThemeConfig.AssetsOrigin(""));
    }

    [Fact]
    public void SiteName_IsRequired() =>
        Assert.False(new WebLogicConfig { SiteName = " " }.Validate().IsValid);

    [Fact]
    public void Compression_and_etags_are_off_by_default()
    {
        var config = new WebLogicConfig();
        Assert.False(config.Compression.Enabled);
        Assert.False(config.Cache.ETags);
    }

    [Theory]
    [InlineData("application/manifest+json", true)]
    [InlineData("text", false)]
    [InlineData("text/ html", false)]
    public void Compression_mime_types_are_validated(string mimeType, bool valid)
    {
        var config = new WebLogicConfig();
        config.Compression.MimeTypes.Add(mimeType);
        Assert.Equal(valid, config.Validate().IsValid);
    }
}
