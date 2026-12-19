using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Stores;

/// <summary>
/// Where the signing keys live. Every node of a cluster must share it (and the ASP.NET data protection keys that
/// encrypt the private keys).
/// </summary>
public interface IWebSigningKeyStore
{
    /// <summary>All stored keys.</summary>
    Task<IReadOnlyList<WebSigningKeyRecord>> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Replaces the stored keys.</summary>
    Task SaveAsync(IReadOnlyList<WebSigningKeyRecord> keys, CancellationToken cancellationToken);
}
