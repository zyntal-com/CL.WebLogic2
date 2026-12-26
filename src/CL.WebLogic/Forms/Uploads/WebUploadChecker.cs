using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Forms.Validation;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Uploads;

/// <summary>
/// Checks uploads of file fields: count, size, extension allowlist, content sniffing (the bytes
/// must match the extension) and, for images, format and dimensions.
/// </summary>
public sealed class WebUploadChecker
{
    private const int HeaderBytes = 64 * 1024;
    private const int MaxJpegSegments = 1024;

    private readonly WebLogicConfigHolder _config;
    private readonly WebFormMessages _messages;

    /// <summary>Creates the checker.</summary>
    public WebUploadChecker(WebLogicConfigHolder config, WebFormMessages messages)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _messages = messages ?? throw new ArgumentNullException(nameof(messages));
    }

    /// <summary>Checks and binds the files of <paramref name="field"/>.</summary>
    public Task BindAsync(WebFieldDefinition field, string key, IFormFileCollection files, object model, WebFormErrors errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(field);
        return BindAsync(field, key, files, model, errors, field.File ?? new WebFileRules(), cancellationToken);
    }

    /// <summary>As above with the rules of this request (see <see cref="IWebUploadRules"/>) instead of the field's declared ones.</summary>
    public async Task BindAsync(WebFieldDefinition field, string key, IFormFileCollection files, object model, WebFormErrors errors, WebFileRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(rules);
        var posted = files.GetFiles(key).Where(f => f.Length > 0).ToList();
        if (posted.Count > rules.MaxFiles)
        {
            errors.Add(key, _messages.Format("fileCount", field.Label, rules.MaxFiles));
            return;
        }

        if (rules.MaxTotalBytes is { } maxTotal && posted.Sum(f => f.Length) > maxTotal)
        {
            errors.Add(key, _messages.Format("filesTooLarge", field.Label, FormatBytes(maxTotal)));
            return;
        }

        var accepted = new List<object?>();
        foreach (var file in posted)
        {
            var name = CleanName(file.FileName);
            if (CheckName(field, name, file.Length, rules) is { } refused)
            {
                errors.Add(key, refused);
                continue;
            }
            var (checkedFile, problem) = await CheckContentAsync(field, file, name, whole: true, rules, cancellationToken).ConfigureAwait(false);
            if (problem is not null)
                errors.Add(key, problem);
            else
                accepted.Add(checkedFile);
        }

        if (field.ElementType is not null)
            field.Property.SetValue(model, WebValueConverter.CreateCollection(field.Property.PropertyType, field.ElementType, accepted));
        else if (accepted.Count > 0)
            field.Property.SetValue(model, accepted[0]);
    }

    /// <summary>What a file's name and size already tell: the message when it is refused, or null.</summary>
    internal string? CheckName(WebFieldDefinition field, string name, long length, WebFileRules rules)
    {
        var config = _config.Current.Forms;
        var maxBytes = rules.MaxBytes ?? config.MaxFileBytes;
        if (length > maxBytes)
            return _messages.Format("fileTooLarge", field.Label, name, FormatBytes(maxBytes));
        var extensions = rules.Extensions.Count > 0 ? rules.Extensions : config.AllowedExtensions.Select(e => e.ToLowerInvariant()).ToList();
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return extension.Length == 0 || !extensions.Contains(extension) ? _messages.Format("fileType", field.Label, name) : null;
    }

    /// <summary>Checks the first part of a larger file: the message when its content is refused, or null.</summary>
    internal async Task<string?> CheckBeginningAsync(WebFieldDefinition field, IFormFile part, string name, bool whole, WebFileRules rules, CancellationToken cancellationToken) =>
        (await CheckContentAsync(field, part, name, whole, rules, cancellationToken).ConfigureAwait(false)).Problem;

    private async Task<(WebUploadedFile? File, string? Problem)> CheckContentAsync(WebFieldDefinition field, IFormFile file, string name, bool whole, WebFileRules rules, CancellationToken cancellationToken)
    {
        var header = new byte[(int)Math.Min(HeaderBytes, file.Length)];
        await using (var stream = file.OpenReadStream())
            await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        var detected = FileSignatureSniffer.Detect(header);
        int? width = null, height = null;
        if (ImageHeaderReader.TryRead(header, out var image))
        {
            width = image.Width;
            height = image.Height;
        }
        else if (ImageHeaderReader.IsJpegStart(header) && (file.Length > header.Length || !whole))
        {
            // Metadata (EXIF, ICC, XMP) can push a JPEG's frame header past the first bytes: walk the segments.
            await using var stream = file.OpenReadStream();
            if (await ImageHeaderReader.ReadJpegAsync(stream, MaxJpegSegments, cancellationToken).ConfigureAwait(false) is { } jpeg)
            {
                detected = jpeg.ContentType;
                width = jpeg.Width;
                height = jpeg.Height;
            }
            else if (!whole)
            {
                return (null, null); // the size may stand in a later part; the whole file is checked with the form
            }
        }
        if (!FileSignatureSniffer.Matches(Path.GetExtension(name).ToLowerInvariant(), detected))
            return (null, _messages.Format("fileContent", field.Label, name));
        if (rules.ImagesOnly && width is null)
            return (null, _messages.Format("imageOnly", field.Label, name));
        if ((rules.MaxWidth is { } maxWidth && width > maxWidth) || (rules.MaxHeight is { } maxHeight && height > maxHeight))
            return (null, _messages.Format("imageSize", field.Label, name, rules.MaxWidth?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "∞",
                rules.MaxHeight?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "∞"));
        return (new WebUploadedFile(file, name, FileSignatureSniffer.StoredType(detected), width, height), null);
    }

    /// <summary>A display-safe file name: no path, no control or reserved characters, at most 255 characters.</summary>
    public static string CleanName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/').Split('/')[^1]);
        name = new string([.. name.Where(c => !char.IsControl(c) && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*'))]).Trim().TrimStart('.');
        if (name.Length == 0) name = "file";
        return name.Length > 255 ? name[..255] : name;
    }

    private static string FormatBytes(long bytes) => bytes >= 1024 * 1024
        ? (bytes / (1024.0 * 1024)).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " MB"
        : (bytes / 1024.0).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " KB";
}
