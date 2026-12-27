using System.Security.Cryptography;
using System.Text.Json;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>Who may start an upload: whoever the form was rendered for (<see cref="WebPartGrant"/>).</summary>
public sealed partial class WebPartUploads
{
    private const string GrantPurpose = "CL.WebLogic.Forms.PartUploads.Grant.v1";

    private readonly IDataProtector _grants;

    /// <summary>The address uploads of a field start at, for the visitor of this request.</summary>
    internal string Address(HttpContext http, string form, string key)
    {
        var security = WebSecurityContext.Get(http);
        var identity = security?.Identity ?? WebIdentity.Anonymous;
        var grant = new WebPartGrant(form, security?.TenantId ?? "", identity.IsAuthenticated ? identity.UserId ?? "" : "",
            Now.AddMinutes(_config.Current.Forms.PartUploadLifetimeMinutes).Ticks);
        return $"/_weblogic/forms/{Uri.EscapeDataString(form)}/upload/{Uri.EscapeDataString(key)}?grant={_grants.Protect(JsonSerializer.Serialize(grant))}";
    }

    /// <summary>
    /// Whether the form was rendered for this visitor. One rendered for nobody in particular is public, so it also serves
    /// somebody who has signed in since.
    /// </summary>
    internal bool MayStart(WebRequestContext request, string form, string? grant)
    {
        if (string.IsNullOrEmpty(grant) || grant.Length > 4096)
            return false;
        try
        {
            return JsonSerializer.Deserialize<WebPartGrant>(_grants.Unprotect(grant)) is { } given
                && string.Equals(given.Form, form, StringComparison.OrdinalIgnoreCase)
                && given.Expires > Now.Ticks
                && given.Tenant == (request.Security.TenantId ?? "")
                && (given.User.Length == 0 || (request.Identity.IsAuthenticated && given.User == request.Identity.UserId));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return false;
        }
    }
}
