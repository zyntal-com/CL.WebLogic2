namespace CL.WebLogic.Auth.Users;

/// <summary>An external identity linked to a user.</summary>
/// <param name="Provider">The provider, e.g. <c>steam</c>.</param>
/// <param name="ProviderKey">The user's id at the provider.</param>
public sealed record WebExternalLogin(string Provider, string ProviderKey);
