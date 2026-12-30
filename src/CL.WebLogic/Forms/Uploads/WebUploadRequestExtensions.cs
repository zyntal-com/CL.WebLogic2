using CL.WebLogic.Forms.Models;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Forms.Uploads;

/// <summary>Checking the files of a request that is not a form's.</summary>
public static class WebUploadRequestExtensions
{
    /// <summary>
    /// Reads the request's form and checks the files under <paramref name="name"/> with
    /// <see cref="WebUploadChecker.CheckAsync"/>. The route's authorization, rate limit and body limit, and the
    /// antiforgery check, apply as for any route.
    /// </summary>
    public static async Task<Result<IReadOnlyList<WebUploadedFile>>> CheckUploadsAsync(
        this WebRequestContext request, string name, WebFileRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            return await request.GetRequiredService<WebUploadChecker>().CheckAsync(form.Files, name, rules, label: null, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            return Result<IReadOnlyList<WebUploadedFile>>.Failure(Error.Validation(WebUploadErrorCodes.Unreadable, "The upload could not be read."));
        }
    }
}
