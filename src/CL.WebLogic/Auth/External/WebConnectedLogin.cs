namespace CL.WebLogic.Auth.External;

/// <summary>An external login on a "connected accounts" page.</summary>
/// <param name="Provider">The provider's name, used to unlink it.</param>
/// <param name="DisplayName">What to call it; the name when the provider is no longer registered.</param>
/// <param name="CanRemove">False when it is the only way left to sign in.</param>
public sealed record WebConnectedLogin(string Provider, string DisplayName, bool CanRemove);
