using CL.WebLogic.Identity.Models;
using CL.WebLogic.Security.Services;

namespace CL.WebLogic.Identity.Stores;

/// <summary>Keeps the signing keys in memory: new keys on every restart, so issued tokens stop working. For tests and development.</summary>
public sealed class InMemorySigningKeyStore : IWebSigningKeyStore, IWebNodeLocalStore
{
    private IReadOnlyList<WebSigningKeyRecord> _keys = [];

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebSigningKeyRecord>> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Volatile.Read(ref _keys));

    /// <inheritdoc/>
    public Task SaveAsync(IReadOnlyList<WebSigningKeyRecord> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Volatile.Write(ref _keys, [.. keys]);
        return Task.CompletedTask;
    }
}
