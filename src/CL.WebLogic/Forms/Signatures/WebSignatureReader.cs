using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using CL.WebLogic.Forms.Uploads;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Signatures;

/// <summary>
/// Reads what the UI kit's signature field posts: the field <c>name</c> (path data or a typed name),
/// <c>name__kind</c> (<c>drawn</c> or <c>typed</c>) and <c>name__picture</c> (a PNG as a data URL). Without the
/// script only the field comes, and it is the name.
/// </summary>
public static partial class WebSignatureReader
{
    private const int Width = 600;
    private const int Height = 240;
    private const string PicturePrefix = "data:image/png;base64,";

    private static ReadOnlySpan<byte> PngEnd => [0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];

    /// <summary>Checks the signature posted as <paramref name="field"/>.</summary>
    /// <returns>The signature, or a validation error (<see cref="WebSignatureErrorCodes"/>) with a message that may be shown.</returns>
    public static Result<WebSignature> Read(IFormCollection form, string field, WebSignatureRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentException.ThrowIfNullOrEmpty(field);
        rules ??= new WebSignatureRules();
        var values = form[field];
        var kinds = form[field + "__kind"];
        var pictures = form[field + "__picture"];
        if (values.Count > 1 || kinds.Count > 1 || pictures.Count > 1)
            return Invalid();
        var value = values.ToString();
        if (string.IsNullOrWhiteSpace(value))
            return Refuse(WebSignatureErrorCodes.Missing, "Please sign.");

        WebSignatureKind kind;
        switch (kinds.ToString())
        {
            case "drawn":
                kind = WebSignatureKind.Drawn;
                if (value.Length > rules.MaxPathLength || !IsDrawing(value, rules.MinStrokeLength))
                    return Invalid();
                break;
            case "typed" or "" when rules.AllowTyped:
                kind = WebSignatureKind.Typed;
                value = value.Trim();
                if (value.Length > rules.MaxNameLength || !IsName(value))
                    return Invalid();
                break;
            default:
                return Invalid();
        }

        ReadOnlyMemory<byte>? picture = null;
        var sent = pictures.ToString();
        if (sent.Length > 0)
        {
            if (ReadPicture(sent, rules.MaxPictureBytes) is not { } bytes)
                return Refuse(WebSignatureErrorCodes.Picture, "The picture of the signature could not be accepted.");
            picture = bytes;
        }
        else if (rules.RequirePicture)
        {
            return Refuse(WebSignatureErrorCodes.Picture, "The picture of the signature is missing.");
        }

        return Result<WebSignature>.Success(new WebSignature(kind, value, picture));

        static Result<WebSignature> Invalid() => Refuse(WebSignatureErrorCodes.Invalid, "The signature could not be accepted. Sign again.");
        static Result<WebSignature> Refuse(string code, string message) => Result<WebSignature>.Failure(Error.Validation(code, message));
    }

    private static bool IsDrawing(string path, int minLength)
    {
        if (!Path().IsMatch(path))
            return false;
        double length = 0;
        (int X, int Y)? last = null;
        int? x = null;
        foreach (var match in Token().EnumerateMatches(path))
        {
            var token = path.AsSpan(match.Index, match.Length);
            if (token[0] == 'M')
                last = null; // the pen was lifted
            if (!char.IsAsciiDigit(token[0]))
                token = token[1..];
            var number = int.Parse(token, NumberStyles.None, CultureInfo.InvariantCulture);
            if (x is null)
            {
                x = number;
                continue;
            }
            var point = (X: x.Value, Y: number);
            x = null;
            if (point.X > Width || point.Y > Height)
                return false;
            if (last is { } from)
                length += Math.Sqrt(Math.Pow(point.X - from.X, 2) + Math.Pow(point.Y - from.Y, 2));
            last = point;
        }
        return length >= minLength;
    }

    private static bool IsName(string name)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsSurrogatePair(name, i))
                i++;
            else if (char.IsControl(name[i]) || !XmlConvert.IsXmlChar(name[i]))
                return false;
        }
        return name.Length > 0;
    }

    private static byte[]? ReadPicture(string url, int maxBytes)
    {
        if (!url.StartsWith(PicturePrefix, StringComparison.Ordinal) || url.Length - PicturePrefix.Length > (maxBytes + 2L) / 3 * 4)
            return null;
        var bytes = new byte[(url.Length - PicturePrefix.Length) / 4 * 3 + 3];
        if (!Convert.TryFromBase64Chars(url.AsSpan(PicturePrefix.Length), bytes, out var written) || written > maxBytes)
            return null;
        var data = bytes.AsSpan(0, written);
        return ImageHeaderReader.TryRead(data, out var image) && image is { ContentType: "image/png", Width: Width, Height: Height } && data.EndsWith(PngEnd)
            ? data.ToArray()
            : null;
    }

    // The kit's own shape: "M12 80 Q20 70 24 66 L30 60", one M per stroke.
    [GeneratedRegex(@"^(?:M[0-9]{1,3} [0-9]{1,3}(?: [QL]?[0-9]{1,3} [0-9]{1,3})*)+$", RegexOptions.NonBacktracking)]
    private static partial Regex Path();

    [GeneratedRegex("[MQL]?[0-9]+", RegexOptions.NonBacktracking)]
    private static partial Regex Token();
}
