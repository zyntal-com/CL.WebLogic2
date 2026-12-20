namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Symbolic link checks for theme files. <see cref="Path.GetFullPath(string)"/> does not resolve
/// links, so a link anywhere below the theme root (a Git theme can carry them) could point outside
/// it. The root itself is the operator's choice and may be a link.
/// </summary>
internal static class ThemeLinks
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// The folder of theme <paramref name="name"/> next to the configured theme, or null when it is not a
    /// theme there: an invalid name, no <c>theme.json</c>, or a link to a folder elsewhere.
    /// </summary>
    public static string? SiblingTheme(string configuredRoot, string? name)
    {
        if (name is null || !WebThemeManifestReader.IsFolderName(name))
            return null;
        var configured = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredRoot));
        var folder = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(configured) ?? configured, name));
        return folder.Exists && folder.LinkTarget is null && File.Exists(Path.Combine(folder.FullName, WebThemeManifestReader.FileName))
            ? folder.FullName
            : null;
    }

    /// <summary>True when <paramref name="file"/> or any folder between it and <paramref name="root"/> is a link.</summary>
    public static bool AnyBelow(string root, FileInfo file) =>
        file.LinkTarget is not null || AnyBelow(root, file.Directory);

    /// <summary>True when <paramref name="folder"/> or any folder between it and <paramref name="root"/> is a link, or it is not under the root.</summary>
    public static bool AnyBelow(string root, DirectoryInfo? folder)
    {
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        for (; folder is not null; folder = folder.Parent)
        {
            if (string.Equals(Path.TrimEndingDirectorySeparator(folder.FullName), top, PathComparison))
                return false;
            if (folder.LinkTarget is not null)
                return true;
        }
        return true; // not under the root at all
    }
}
