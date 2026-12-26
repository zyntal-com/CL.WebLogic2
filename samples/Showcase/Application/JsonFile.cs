using System.Text.Json;
using System.Text.Json.Serialization;

namespace Showcase.Application;

/// <summary>
/// One JSON file: read from memory, written as a whole (temp file, then rename) after a change.
/// Where data lives is the site's own choice; swap this for a database when one file is not enough.
/// </summary>
/// <typeparam name="T">What is in the file.</typeparam>
public class JsonFile<T> : IDisposable where T : class
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;
    private readonly Func<T> _first;
    private T? _state;

    /// <summary>The file at <paramref name="path"/>; when there is none it starts with <paramref name="first"/>.</summary>
    public JsonFile(string path, Func<T> first)
    {
        _path = path;
        _first = first;
    }

    /// <summary>Reads something. <paramref name="read"/> must copy what it returns, not hand out the stored lists.</summary>
    public async Task<TResult> ReadAsync<TResult>(Func<T, TResult> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return read(Load());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Changes something and saves the file.</summary>
    public async Task<TResult> ChangeAsync<TResult>(Func<T, TResult> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = Load();
            var result = change(state);
            var temp = _path + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(state, Options), cancellationToken).ConfigureAwait(false);
            File.Move(temp, _path, overwrite: true);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Frees the lock.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            _gate.Dispose();
    }

    private T Load() => _state ??= (File.Exists(_path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(_path), Options) : null) ?? _first();
}
