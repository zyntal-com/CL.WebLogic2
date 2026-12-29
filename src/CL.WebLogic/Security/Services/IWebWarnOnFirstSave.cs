namespace CL.WebLogic.Security.Services;

/// <summary>
/// A built-in in-memory store that most apps never use: instead of a warning at startup,
/// <see cref="DevelopmentStoreGuard"/> gives it one to log when something is first saved.
/// </summary>
internal interface IWebWarnOnFirstSave
{
    /// <summary>Called once, by the first save.</summary>
    Action? FirstSave { set; }
}
