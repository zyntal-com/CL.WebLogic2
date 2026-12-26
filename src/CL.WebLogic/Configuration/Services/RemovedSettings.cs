using System.Text.Json;
using System.Text.Json.Nodes;

namespace CL.WebLogic.Configuration.Services;

/// <summary>
/// Settings this version no longer reads and that stop startup while a configuration file has them. CodeLogic validates a
/// configuration without saying which file it came from, so the library looks into the file itself and logs its full path.
/// </summary>
internal static class RemovedSettings
{
    /// <summary>Name of the configuration file.</summary>
    public const string FileName = "config.weblogic.json";

    private static readonly (string Section, string Key)[] Keys = [("forms", "renderer"), ("client", "uiAdapter")];

    /// <summary>What to do about a removed key (for validation messages).</summary>
    public static string Message(string section, string key, string value) =>
        $"\"{section}.{key}\" (\"{value}\") was removed in 5.2: delete the key \"{key}\" from \"{section}\" in Libraries/CL.WebLogic/{FileName}, "
        + "and from any code that writes that file, and set the top-level \"uiKit\" to a registered UI kit (see the guide 'Upgrading to UI kits')";

    /// <summary>The removed keys that have a value in the file at <paramref name="path"/>, as <c>section.key</c>; none when it cannot be read.</summary>
    public static IReadOnlyList<string> Find(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            var root = JsonNode.Parse(File.ReadAllText(path), new JsonNodeOptions { PropertyNameCaseInsensitive = true }, options) as JsonObject;
            return [.. Keys.Where(k => (root?[k.Section] as JsonObject)?[k.Key] is not null).Select(k => $"{k.Section}.{k.Key}")];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return []; // loading the file reports what is wrong with it
        }
    }
}
