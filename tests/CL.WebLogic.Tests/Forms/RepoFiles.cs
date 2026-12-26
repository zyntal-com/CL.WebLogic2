namespace CL.WebLogic.Tests.Forms;

/// <summary>Files of this repository, found from the test's output folder (CI builds rewrite compiler source paths).</summary>
internal static class RepoFiles
{
    /// <summary>The repository's folder.</summary>
    public static string Root { get; } = Find();

    /// <summary>A path below it.</summary>
    public static string Path(string relative) => System.IO.Path.Combine(Root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(folder.FullName, "CL.WebLogic2.slnx")))
                return folder.FullName;
        }
        throw new InvalidOperationException($"CL.WebLogic2.slnx is not in a folder above {AppContext.BaseDirectory}.");
    }
}
