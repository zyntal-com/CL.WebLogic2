namespace CL.WebLogic.UiKits.Models;

/// <summary>A script a UI kit needs.</summary>
/// <param name="Path">Theme asset path, or <c>name:path</c> for a file a plugin contributed.</param>
/// <param name="IsModule">True for an ES module, false for a classic (deferred) script.</param>
public sealed record WebUiKitScript(string Path, bool IsModule);
