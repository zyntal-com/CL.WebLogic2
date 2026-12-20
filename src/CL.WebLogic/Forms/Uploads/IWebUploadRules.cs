using CL.WebLogic.Forms.Models;
using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.Forms.Uploads;

/// <summary>
/// Upload limits decided per request (per tenant, plan or remaining quota), which the constants of
/// <c>[WebFile]</c> cannot express. Register with <c>web.UseUploadRules&lt;T&gt;()</c>; without it the declared rules apply.
/// </summary>
public interface IWebUploadRules
{
    /// <summary>
    /// The rules for <paramref name="field"/> of form <paramref name="formId"/> in this request; return
    /// <paramref name="declared"/> to leave them unchanged. An empty extension list means <c>Forms.AllowedExtensions</c>.
    /// </summary>
    ValueTask<WebFileRules> ResolveAsync(WebRequestContext request, string formId, WebFieldDefinition field, WebFileRules declared, CancellationToken cancellationToken);
}
