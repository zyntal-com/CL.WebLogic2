using System.Buffers.Binary;
using System.Text;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Forms.Uploads;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Forms;

/// <summary>Markup detection past offset 0 and in UTF-16, and JPEGs with large metadata.</summary>
public sealed class UploadSniffingTests
{
    [Theory]
    [InlineData("Hello there.\n<script>alert(1)</script>")]
    [InlineData("just text <svg/onload=alert(1)>")]
    [InlineData("notes\n<!DOCTYPE html><p>x</p>")]
    [InlineData("a\n<iframe src=//evil.example></iframe>")]
    [InlineData("a\n<p onmouseover=\"alert(1)\">x</p>")]
    [InlineData("a\n<a href=\"javascript:alert(1)\">x</a>")]
    [InlineData("a\n<svg:svg xmlns:svg=\"http://www.w3.org/2000/svg\"/>")]
    public void Active_markup_after_leading_text_is_markup(string text)
    {
        Assert.Equal(FileSignatureSniffer.Markup, FileSignatureSniffer.Detect(Encoding.UTF8.GetBytes(text)));
        Assert.False(FileSignatureSniffer.Matches(".html", FileSignatureSniffer.Detect(Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public void Markup_in_single_byte_encodings_is_found()
    {
        byte[] latin1 = [.. Encoding.Latin1.GetBytes("caf\u00e9 "), .. "<script>alert(1)</script>"u8];
        Assert.Equal(FileSignatureSniffer.Markup, FileSignatureSniffer.Detect(latin1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Utf16_with_a_byte_order_mark_is_decoded(bool littleEndian)
    {
        var encoding = littleEndian ? Encoding.Unicode : Encoding.BigEndianUnicode;
        byte[] markup = [.. encoding.GetPreamble(), .. encoding.GetBytes("<html><script>alert(1)</script></html>")];
        byte[] text = [.. encoding.GetPreamble(), .. encoding.GetBytes("plain words, nothing else")];

        Assert.Equal(FileSignatureSniffer.Markup, FileSignatureSniffer.Detect(markup));
        Assert.False(FileSignatureSniffer.Matches(".svg", FileSignatureSniffer.Detect(markup)));
        Assert.Equal("text/plain", FileSignatureSniffer.Detect(text));
    }

    [Theory]
    [InlineData("a < b and c > d")]
    [InlineData("x <settings> y")]
    [InlineData("1 <2 and 3<4")]
    public void Plain_text_with_angle_brackets_stays_text(string text) =>
        Assert.Equal("text/plain", FileSignatureSniffer.Detect(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Text_files_still_accept_markup_as_text() =>
        Assert.True(FileSignatureSniffer.Matches(".txt", FileSignatureSniffer.Detect("notes <script>x</script>"u8)));

    /// <summary>A JPEG whose APP1 segments (metadata) total <paramref name="metadataBytes"/> before the frame header.</summary>
    private static byte[] Jpeg(int width, int height, int metadataBytes)
    {
        var data = new List<byte> { 0xFF, 0xD8 };
        while (metadataBytes > 0)
        {
            var chunk = Math.Min(metadataBytes, 65_000);
            data.AddRange([0xFF, 0xE1, (byte)((chunk + 2) >> 8), (byte)(chunk + 2)]);
            data.AddRange(new byte[chunk]);
            metadataBytes -= chunk;
        }
        var frame = new byte[10];
        frame[0] = 0xFF; frame[1] = 0xC0;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), 8 + 9);
        frame[4] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(5), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(7), (ushort)width);
        data.AddRange(frame);
        data.AddRange(new byte[16]);
        return [.. data];
    }

    [Fact]
    public async Task Jpegs_with_more_than_64_KB_of_metadata_are_read()
    {
        var bytes = Jpeg(640, 480, 200_000);
        var info = await ImageHeaderReader.ReadJpegAsync(new MemoryStream(bytes), 1024, CancellationToken.None);
        Assert.Equal(new ImageInfo("image/jpeg", 640, 480), info);

        var checker = new WebUploadChecker(FormTestServices.Config(), FormTestServices.Messages);
        var field = WebFormDefinitionBuilder.Build(typeof(UploadForm)).Field(nameof(UploadForm.Avatar))!;
        var files = new FormFileCollection { new FormFile(new MemoryStream(bytes), 0, bytes.Length, "Avatar", "big.jpg") };
        var model = new UploadForm();
        var errors = new WebFormErrors();

        await checker.BindAsync(field, "Avatar", files, model, errors, new WebFileRules { Extensions = [".jpg"], ImagesOnly = true, MaxBytes = 1024 * 1024 }, CancellationToken.None);

        Assert.False(errors.Any, string.Join(", ", errors.Fields.SelectMany(e => e.Value)));
        Assert.Equal(640, model.Avatar!.Width);
        Assert.Equal("image/jpeg", model.Avatar.DetectedType);
    }

    [Fact]
    public async Task Truncated_jpegs_are_not_read()
    {
        var bytes = Jpeg(640, 480, 200_000)[..100_000];
        Assert.Null(await ImageHeaderReader.ReadJpegAsync(new MemoryStream(bytes), 1024, CancellationToken.None));
    }
}
