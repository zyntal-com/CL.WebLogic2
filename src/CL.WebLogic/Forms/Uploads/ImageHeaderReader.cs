using System.Buffers.Binary;

namespace CL.WebLogic.Forms.Uploads;

/// <summary>Reads the format and dimensions of PNG, JPEG, GIF, WebP and BMP images from their first bytes (no image library).</summary>
public static class ImageHeaderReader
{
    /// <summary>Reads <paramref name="data"/>; false when it is not a supported image or the header is cut off.</summary>
    public static bool TryRead(ReadOnlySpan<byte> data, out ImageInfo info)
    {
        info = default;
        if (data.Length >= 24 && data[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return Make("image/png", BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]), out info);

        if (data.Length >= 10 && (data[..6].SequenceEqual("GIF87a"u8) || data[..6].SequenceEqual("GIF89a"u8)))
            return Make("image/gif", BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[8..]), out info);

        if (data.Length >= 26 && data[0] == 'B' && data[1] == 'M')
        {
            // Height is negative for top-down bitmaps; int.MinValue has no absolute value.
            var height = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
            return Make("image/bmp", BinaryPrimitives.ReadInt32LittleEndian(data[18..]), height == int.MinValue ? 0 : Math.Abs(height), out info);
        }

        if (data.Length >= 30 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
            return ReadWebP(data, out info);

        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return ReadJpeg(data, out info);
        return false;
    }

    private static bool ReadWebP(ReadOnlySpan<byte> data, out ImageInfo info)
    {
        info = default;
        var chunk = data[12..16];
        if (chunk.SequenceEqual("VP8 "u8) && data.Length >= 30)
            return Make("image/webp", BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF, out info);
        if (chunk.SequenceEqual("VP8L"u8) && data.Length >= 25)
        {
            int b0 = data[21], b1 = data[22], b2 = data[23], b3 = data[24];
            return Make("image/webp", 1 + (((b1 & 0x3F) << 8) | b0), 1 + (((b3 & 0x0F) << 10) | (b2 << 2) | ((b1 & 0xC0) >> 6)), out info);
        }
        if (chunk.SequenceEqual("VP8X"u8) && data.Length >= 30)
            return Make("image/webp", 1 + (data[24] | (data[25] << 8) | (data[26] << 16)), 1 + (data[27] | (data[28] << 8) | (data[29] << 16)), out info);
        return false;
    }

    private static bool ReadJpeg(ReadOnlySpan<byte> data, out ImageInfo info)
    {
        info = default;
        var position = 2;
        while (position + 9 < data.Length)
        {
            if (data[position] != 0xFF)
                return false;
            var marker = data[position + 1];
            if (marker == 0xFF)
            {
                position++; // fill byte
                continue;
            }
            var isFrame = marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
            if (isFrame)
                return Make("image/jpeg", BinaryPrimitives.ReadUInt16BigEndian(data[(position + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(data[(position + 5)..]), out info);
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                position += 2;
                continue;
            }
            var length = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 2)..]);
            if (length < 2)
                return false;
            position += 2 + length;
        }
        return false;
    }

    /// <summary>True when <paramref name="data"/> starts like a JPEG (its frame header may lie further on).</summary>
    internal static bool IsJpegStart(ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    /// <summary>
    /// Reads a JPEG's dimensions from a stream by skipping segments by their length, for files whose metadata
    /// (EXIF, ICC, XMP) pushes the frame header past the bytes <see cref="TryRead"/> was given. Only segment headers are
    /// read; at most <paramref name="maxSegments"/> segments are walked and the stream is never read past its end.
    /// </summary>
    internal static async ValueTask<ImageInfo?> ReadJpegAsync(Stream stream, int maxSegments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buffer = new byte[9];
        if (!await ReadExactlyAsync(stream, buffer.AsMemory(0, 2), cancellationToken).ConfigureAwait(false) || buffer[0] != 0xFF || buffer[1] != 0xD8)
            return null;
        for (var segments = 0; segments < maxSegments; segments++)
        {
            if (!await ReadExactlyAsync(stream, buffer.AsMemory(0, 2), cancellationToken).ConfigureAwait(false) || buffer[0] != 0xFF)
                return null;
            var marker = buffer[1];
            while (marker == 0xFF)
            {
                if (!await ReadExactlyAsync(stream, buffer.AsMemory(1, 1), cancellationToken).ConfigureAwait(false))
                    return null;
                marker = buffer[1];
            }
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
                continue;
            if (!await ReadExactlyAsync(stream, buffer.AsMemory(0, 2), cancellationToken).ConfigureAwait(false))
                return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(buffer);
            if (length < 2)
                return null;
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (length < 7 || !await ReadExactlyAsync(stream, buffer.AsMemory(0, 5), cancellationToken).ConfigureAwait(false))
                    return null;
                return Make("image/jpeg", BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(3)), BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(1)), out var info) ? info : null;
            }
            if (!await SkipAsync(stream, length - 2, cancellationToken).ConfigureAwait(false))
                return null;
        }
        return null;
    }

    private static async ValueTask<bool> ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken) =>
        await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false) == buffer.Length;

    private static async ValueTask<bool> SkipAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        if (stream.CanSeek)
        {
            if (stream.Position + count > stream.Length)
                return false;
            stream.Seek(count, SeekOrigin.Current);
            return true;
        }
        var scratch = new byte[Math.Min(count, 8192)];
        while (count > 0)
        {
            var read = await stream.ReadAsync(scratch.AsMemory(0, Math.Min(count, scratch.Length)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return false;
            count -= read;
        }
        return true;
    }

    private static bool Make(string type, int width, int height, out ImageInfo info)
    {
        info = new ImageInfo(type, width, height);
        return width > 0 && height > 0;
    }
}
