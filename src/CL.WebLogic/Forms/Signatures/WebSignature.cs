using System.Globalization;
using System.Security;

namespace CL.WebLogic.Forms.Signatures;

/// <summary>A signature that passed <see cref="WebSignatureReader"/>.</summary>
public sealed record WebSignature
{
    internal WebSignature(WebSignatureKind kind, string value, ReadOnlyMemory<byte>? picture)
    {
        Kind = kind;
        Value = value;
        Picture = picture;
    }

    /// <summary>Drawn or typed.</summary>
    public WebSignatureKind Kind { get; }

    /// <summary>SVG path data in a box of 600 × 240 (drawn), or the name (typed). Store this.</summary>
    public string Value { get; }

    /// <summary>
    /// The PNG the browser made, or null. Its format and size are checked, but not what it shows: the browser can send
    /// any picture. Where the picture matters as evidence, use <see cref="ToSvg"/> instead.
    /// </summary>
    public ReadOnlyMemory<byte>? Picture { get; }

    /// <summary>A picture made on the server from <see cref="Value"/>: black on white, safe to serve as <c>image/svg+xml</c>.</summary>
    public string ToSvg()
    {
        var content = Kind == WebSignatureKind.Drawn
            ? $"<path d=\"{Value}\" fill=\"none\" stroke=\"black\" stroke-width=\"3.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>"
            : $"<text x=\"300\" y=\"120\" text-anchor=\"middle\" dominant-baseline=\"middle\" font-family=\"cursive\" font-style=\"italic\" font-size=\"48\">{SecurityElement.Escape(Value)}</text>";
        return string.Create(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 600 240\" width=\"600\" height=\"240\"><rect width=\"600\" height=\"240\" fill=\"white\"/>{content}</svg>");
    }
}
