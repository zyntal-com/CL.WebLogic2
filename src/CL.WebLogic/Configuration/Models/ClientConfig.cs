using System.Text.Json.Serialization;
using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>The WebLogic client runtime (<c>{weblogic_scripts}</c>).</summary>
public sealed class ClientConfig
{
    /// <summary>Emit the client from <c>{weblogic_scripts}</c>.</summary>
    [ConfigField(Label = "Enabled", Group = "Client", Order = 1)]
    public bool Enabled { get; set; } = true;

    /// <summary><c>module</c> (ES module bundle) or <c>classic</c> (IIFE script).</summary>
    [ConfigField(Label = "Script Format", Description = "module or classic", Group = "Client", Order = 3, Collapsed = true)]
    public string Format { get; set; } = "module";

    /// <summary>Partial page navigation for pages with a <c>[data-wl-shell]</c> element.</summary>
    [ConfigField(Label = "Partial Navigation", Group = "Client", Order = 4)]
    public bool Navigation { get; set; } = true;

    /// <summary>
    /// When an action, form, upload or dashboard save is refused because the sign-in is too old
    /// (<c>RequireRecentSignIn</c>), the client goes to the route's login page with <c>reauth=1</c> and a
    /// <c>returnUrl</c> for the page it was on. What was typed on that page is lost.
    /// </summary>
    [ConfigField(Label = "Redirect to sign in again", Group = "Client", Order = 7)]
    public bool RedirectOnReauthentication { get; set; }

    /// <summary>Include <c>weblogic.css</c> (styles for the <c>plain</c> kit and the parts no kit styles).</summary>
    [ConfigField(Label = "Include Stylesheet", Group = "Client", Order = 5, Collapsed = true)]
    public bool IncludeStylesheet { get; set; } = true;

    /// <summary>Serve the client test page at <c>/_weblogic/tests</c> in the Development environment.</summary>
    [ConfigField(Label = "Test Page (Development)", Group = "Client", Order = 6, Collapsed = true)]
    public bool TestPageInDevelopment { get; set; } = true;

    /// <summary>Removed in 5.2: startup fails while it is set. Use <see cref="WebLogicConfig.UiKit"/>.</summary>
    [Obsolete("Removed in 5.2: use WebLogicConfig.UiKit.")]
    [ConfigField(Label = "UI Adapter (removed)", Description = "Removed in 5.2: use UI Kit.", Group = "Client", Order = 99, Collapsed = true)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UiAdapter { get; set; }
}
