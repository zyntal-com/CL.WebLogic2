using System.Security.Cryptography;
using System.Text;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>Where parts are kept. On Unix only the application's own account can read them.</summary>
public sealed partial class WebPartUploads
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _defaultFolder;

    /// <summary>The folder parts are kept in.</summary>
    public string Folder => _config.Current.Forms.PartUploadFolder is { Length: > 0 } folder ? Path.GetFullPath(folder) : _defaultFolder;

    // One per application: two on the same machine must not share room, or clean up each other's files.
    private static string DefaultFolder(string application) => Path.Combine(Path.GetTempPath(),
        "weblogic-uploads-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(application)).AsSpan(0, 6)));

    private DirectoryInfo EnsureFolder()
    {
        var path = Folder;
        var folder = CreatePrivate(path);
        // The temporary folder is everybody's: another account may have made this one first. A configured folder is the app's to guard.
        if (!OperatingSystem.IsWindows() && path == _defaultFolder)
        {
            if (folder.LinkTarget is not null)
                throw new IOException($"The upload folder '{path}' is a link. Remove it, or set Forms.PartUploadFolder.");
            File.SetUnixFileMode(path, OwnerOnly); // fails when somebody else owns it
        }
        return folder;
    }

    private static DirectoryInfo CreatePrivate(string path) =>
        OperatingSystem.IsWindows() ? Directory.CreateDirectory(path) : Directory.CreateDirectory(path, OwnerOnly);

    private static FileStreamOptions PartFileOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 81920, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }
}
