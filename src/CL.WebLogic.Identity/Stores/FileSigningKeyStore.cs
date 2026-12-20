using System.Text.Json;
using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Stores;

/// <summary>
/// Keeps the signing keys in a JSON file (private keys encrypted with data protection, so persist those keys too;
/// on Unix the file is readable by its owner only). Fine for one server or several sharing a folder: the file is
/// replaced whole, and when two servers rotate at once each re-reads it and uses the keys that were written last.
/// </summary>
public sealed class FileSigningKeyStore : IWebSigningKeyStore, IDisposable
{
    private readonly string _path;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly SemaphoreSlim _lock = new(1, 1);

    // Owner read/write only on Unix: the file holds the (encrypted) private keys.
    private static readonly FileStreamOptions CreateOptions = OperatingSystem.IsWindows()
        ? new() { Mode = FileMode.CreateNew, Access = FileAccess.Write }
        : new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite };

    /// <summary>Uses the file at <paramref name="path"/>.</summary>
    public FileSigningKeyStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    /// <inheritdoc/>
    public void Dispose() => _lock.Dispose();

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WebSigningKeyRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return [];
        await using var stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<List<WebSigningKeyRecord>>(stream, cancellationToken: cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <inheritdoc/>
    public async Task SaveAsync(IReadOnlyList<WebSigningKeyRecord> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await using (var stream = new FileStream(temporary, CreateOptions))
                await JsonSerializer.SerializeAsync(stream, keys, Indented, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }
}
