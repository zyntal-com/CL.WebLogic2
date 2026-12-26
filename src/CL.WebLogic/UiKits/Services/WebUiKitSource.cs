using System.Reflection;

namespace CL.WebLogic.UiKits.Services;

/// <summary>Where a kit's JSON comes from: a file, an embedded resource or code.</summary>
public sealed class WebUiKitSource
{
    private readonly Func<string> _read;

    private WebUiKitSource(string name, Func<string> read)
    {
        Name = name;
        _read = read;
    }

    /// <summary>The file or resource name (used in messages).</summary>
    public string Name { get; }

    /// <summary>A file. A relative path is looked up in the application's folder (<see cref="AppContext.BaseDirectory"/>), then the working folder.</summary>
    public static WebUiKitSource File(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new WebUiKitSource(path, () =>
        {
            var file = new FileInfo(Path.Combine(AppContext.BaseDirectory, path));
            if (!file.Exists)
                file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists)
                throw new WebUiKitException(path, [$"the file does not exist (looked in {AppContext.BaseDirectory} and {Environment.CurrentDirectory})"]);
            if (file.Length > WebUiKitRules.MaxBytes)
                throw new WebUiKitException(path, [$"is larger than {WebUiKitRules.MaxBytes / 1024} KB"]);
            return System.IO.File.ReadAllText(file.FullName);
        });
    }

    /// <summary>An embedded resource, by its full name.</summary>
    public static WebUiKitSource Resource(Assembly assembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        return new WebUiKitSource(resourceName, () =>
        {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new WebUiKitException(resourceName, [$"the resource is not in {assembly.GetName().Name}"]);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    /// <summary>JSON text built in code. <paramref name="name"/> is used in messages.</summary>
    public static WebUiKitSource Json(string json, string name = "code")
    {
        ArgumentNullException.ThrowIfNull(json);
        return new WebUiKitSource(name, () => json);
    }

    internal WebUiKitDocument Read()
    {
        try
        {
            return WebUiKitReader.Read(_read(), Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WebUiKitException(Name, [$"cannot be read: {ex.Message}"]);
        }
    }
}
