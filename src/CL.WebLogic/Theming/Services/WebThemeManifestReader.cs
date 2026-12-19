using System.Text.Json;
using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>Reads and checks <c>theme.json</c>.</summary>
public static class WebThemeManifestReader
{
    /// <summary>The manifest's file name in a theme folder.</summary>
    public const string FileName = "theme.json";

    /// <summary>Reads the manifest of <paramref name="themeFolder"/>; an empty manifest when it has none.</summary>
    /// <exception cref="InvalidDataException">The manifest is not valid.</exception>
    public static WebThemeManifest Read(string themeFolder)
    {
        var path = Path.Combine(themeFolder, FileName);
        var file = new FileInfo(path);
        if (!file.Exists)
            return new WebThemeManifest();
        if (file.LinkTarget is not null)
            throw new InvalidDataException($"{path}: theme.json may not be a link.");
        if (file.Length > 256 * 1024)
            throw new InvalidDataException($"{path}: theme.json is larger than 256 KB.");
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    /// <summary>Parses manifest JSON.</summary>
    /// <exception cref="InvalidDataException">The manifest is not valid.</exception>
    public static WebThemeManifest Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("theme.json must be an object.");

        var parent = OptionalString(root, "parent");
        if (parent is not null && !IsFolderName(parent))
            throw new InvalidDataException($"'parent' must be the name of a folder next to this theme, not '{parent}'.");

        var settings = new Dictionary<string, WebThemeSettingDefinition>(StringComparer.Ordinal);
        if (root.TryGetProperty("settings", out var list))
        {
            if (list.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("'settings' must be an object.");
            foreach (var property in list.EnumerateObject())
                settings[property.Name] = ParseSetting(property.Name, property.Value);
        }
        return new WebThemeManifest { Name = OptionalString(root, "name"), Parent = parent, Settings = settings };
    }

    /// <summary>True for a theme folder name: letters, digits, '.', '-' and '_', not starting with '.'.</summary>
    public static bool IsFolderName(string name) =>
        name.Length is > 0 and <= 64 && name[0] != '.' && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>True for a setting name: a letter, then letters, digits, '-' and '_'.</summary>
    public static bool IsSettingName(string name) =>
        name.Length is > 0 and <= 64 && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static WebThemeSettingDefinition ParseSetting(string name, JsonElement value)
    {
        if (!IsSettingName(name))
            throw new InvalidDataException($"Setting name '{name}' must start with a letter and use only letters, digits, '-' and '_'.");
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Setting '{name}' must be an object.");
        var typeName = OptionalString(value, "type") ?? throw new InvalidDataException($"Setting '{name}' needs a 'type'.");
        if (!Enum.TryParse<WebThemeSettingType>(typeName, ignoreCase: true, out var type) || !Enum.IsDefined(type) || char.IsAsciiDigit(typeName[0]))
            throw new InvalidDataException($"Setting '{name}' has an unknown type '{typeName}' (color, length, number, font, url, text, boolean or choice).");
        var choices = value.TryGetProperty("choices", out var c) && c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList()
            : [];
        var definition = new WebThemeSettingDefinition
        {
            Type = type,
            Default = value.TryGetProperty("default", out var d) ? d.ValueKind switch
            {
                JsonValueKind.String => d.GetString()!,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => d.GetRawText(),
                _ => throw new InvalidDataException($"Setting '{name}' has a default that is not a string, number or boolean.")
            } : throw new InvalidDataException($"Setting '{name}' needs a 'default'."),
            Label = OptionalString(value, "label"),
            Choices = choices
        };
        if (type == WebThemeSettingType.Choice && choices.Count == 0)
            throw new InvalidDataException($"Setting '{name}' is a choice without 'choices'.");
        if (!WebThemeSettingValues.IsValid(definition, definition.Default))
            throw new InvalidDataException($"The default of setting '{name}' is not a valid {typeName}.");
        return definition;
    }

    private static string? OptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : throw new InvalidDataException($"'{name}' must be a string.") : null;
}
