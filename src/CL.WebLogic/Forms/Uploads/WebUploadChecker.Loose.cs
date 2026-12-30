using CL.WebLogic.Forms.Models;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Uploads;

public sealed partial class WebUploadChecker
{
    /// <summary>
    /// Checks files that are not part of a form, such as what a drop zone or an image editor posts on its own: the same
    /// checks as for a file field (count, size, extension, content, image size), all or nothing. Files posted under
    /// other names are not looked at and not returned.
    /// </summary>
    /// <param name="files">The posted files.</param>
    /// <param name="name">The name the files are posted under.</param>
    /// <param name="rules">What is accepted. The default takes one file of <c>Forms.AllowedExtensions</c>.</param>
    /// <param name="label">What the messages call the files (null = the name).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The accepted files, at least one; or the first thing that is wrong, with a message that may be shown.</returns>
    public async Task<Result<IReadOnlyList<WebUploadedFile>>> CheckAsync(IFormFileCollection files, string name, WebFileRules rules, string? label, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(rules);
        label ??= name;
        var posted = files.GetFiles(name).Where(f => f.Length > 0).ToList();
        if (posted.Count == 0)
            return Refuse(WebUploadErrorCodes.Missing, _messages.Format("fileMissing", label));
        if (posted.Count > rules.MaxFiles)
            return Refuse(WebUploadErrorCodes.TooMany, _messages.Format("fileCount", label, rules.MaxFiles));
        if (rules.MaxTotalBytes is { } maxTotal && posted.Sum(f => f.Length) > maxTotal)
            return Refuse(WebUploadErrorCodes.TooMany, _messages.Format("filesTooLarge", label, FormatBytes(maxTotal)));

        List<WebUploadedFile> accepted = [];
        foreach (var file in posted)
        {
            var fileName = CleanName(file.FileName);
            if (CheckName(label, fileName, file.Length, rules) is { } refused)
                return Refuse(WebUploadErrorCodes.Refused, refused);
            var (checkedFile, problem) = await CheckContentAsync(label, file, fileName, whole: true, rules, cancellationToken).ConfigureAwait(false);
            if (problem is not null)
                return Refuse(WebUploadErrorCodes.Refused, problem);
            accepted.Add(checkedFile!);
        }
        return Result<IReadOnlyList<WebUploadedFile>>.Success(accepted);

        static Result<IReadOnlyList<WebUploadedFile>> Refuse(string code, string message) =>
            Result<IReadOnlyList<WebUploadedFile>>.Failure(Error.Validation(code, message));
    }
}
