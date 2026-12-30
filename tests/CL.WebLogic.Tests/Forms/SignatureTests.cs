using CL.WebLogic.Forms.Signatures;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Tests.Forms;

public sealed class SignatureTests
{
    private const string Line = "M10 20 Q30 40 60 50 L200 90";

    private static FormCollection Form(string value, string? kind = null, string? picture = null)
    {
        var values = new Dictionary<string, StringValues> { ["sign"] = value };
        if (kind is not null) values["sign__kind"] = kind;
        if (picture is not null) values["sign__picture"] = picture;
        return new FormCollection(values);
    }

    private static string Png(int width, int height)
    {
        byte[] data =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, (byte)(width >> 8), (byte)width, 0, 0, (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82
        ];
        return "data:image/png;base64," + Convert.ToBase64String(data);
    }

    [Fact]
    public void A_drawing_with_its_picture_is_accepted()
    {
        var result = WebSignatureReader.Read(Form(Line + "M5 5 L9 9", "drawn", Png(600, 240)), "sign");

        Assert.True(result.IsSuccess);
        Assert.Equal(WebSignatureKind.Drawn, result.Value!.Kind);
        Assert.NotNull(result.Value.Picture);
        Assert.Contains("<path d=\"M10 20 Q30 40 60 50 L200 90M5 5 L9 9\"", result.Value.ToSvg(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("M10 20 L10 20")] // a dot
    [InlineData("M10 20 L900 20")] // outside the box
    [InlineData("M10 20 L10 241")]
    [InlineData("M10 20 L30 40\" onload=\"alert(1)")]
    [InlineData("Ada Lovelace")]
    [InlineData("L10 20 L200 90")]
    public void What_the_pad_cannot_draw_is_refused(string path) =>
        Assert.Equal(WebSignatureErrorCodes.Invalid, WebSignatureReader.Read(Form(path, "drawn"), "sign").Error!.Code);

    [Fact]
    public void Typed_names_are_checked_and_escaped()
    {
        var typed = WebSignatureReader.Read(Form("  <Ada & Co> ", "typed"), "sign");
        Assert.Equal("<Ada & Co>", typed.Value!.Value);
        Assert.Contains("&lt;Ada &amp; Co&gt;", typed.Value.ToSvg(), StringComparison.Ordinal);
        Assert.Equal(WebSignatureKind.Typed, WebSignatureReader.Read(Form("Ada"), "sign").Value!.Kind); // without the script
        Assert.False(WebSignatureReader.Read(Form("A\u0001da", "typed"), "sign").IsSuccess);
        Assert.False(WebSignatureReader.Read(Form(new string('a', 201), "typed"), "sign").IsSuccess);
        Assert.False(WebSignatureReader.Read(Form("Ada", "typed"), "sign", new WebSignatureRules { AllowTyped = false }).IsSuccess);
        Assert.False(WebSignatureReader.Read(Form("Ada", "stamped"), "sign").IsSuccess);
        Assert.Equal(WebSignatureErrorCodes.Missing, WebSignatureReader.Read(Form("  "), "sign").Error!.Code);
    }

    [Fact]
    public void Pictures_must_be_the_pads_png()
    {
        foreach (var picture in new[] { Png(601, 240), "data:image/svg+xml;base64,PHN2Zz4=", "data:image/png;base64,not base64!", "https://example.com/a.png" })
            Assert.Equal(WebSignatureErrorCodes.Picture, WebSignatureReader.Read(Form(Line, "drawn", picture), "sign").Error!.Code);
        Assert.False(WebSignatureReader.Read(Form(Line, "drawn", Png(600, 240)), "sign", new WebSignatureRules { MaxPictureBytes = 20 }).IsSuccess);
        Assert.False(WebSignatureReader.Read(Form(Line, "drawn"), "sign", new WebSignatureRules { RequirePicture = true }).IsSuccess);
        Assert.True(WebSignatureReader.Read(Form(Line, "drawn"), "sign").IsSuccess);
    }
}
