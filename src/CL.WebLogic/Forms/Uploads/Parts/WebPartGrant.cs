namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// That a form was rendered for somebody, protected: the only thing that lets an upload start. The upload addresses cannot
/// know a page's access rule, but whoever got the form has passed it.
/// </summary>
/// <param name="Form">The form.</param>
/// <param name="Tenant">The tenant it was rendered in.</param>
/// <param name="User">The signed-in user it was rendered for; empty when nobody was signed in, so the page is public.</param>
/// <param name="Expires">When it ends (UTC ticks).</param>
internal sealed record WebPartGrant(string Form, string Tenant, string User, long Expires);
