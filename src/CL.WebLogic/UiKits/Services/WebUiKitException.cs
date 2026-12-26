namespace CL.WebLogic.UiKits.Services;

/// <summary>A UI kit that is not valid. The message names the file and every field that is wrong.</summary>
public sealed class WebUiKitException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WebUiKitException(string source, IReadOnlyList<string> errors)
        : base($"UI kit '{source}' is not valid:{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", errors ?? [])}")
    {
        KitSource = source;
        Errors = errors ?? [];
    }

    /// <summary>The file or resource.</summary>
    public string KitSource { get; }

    /// <summary>One message per problem, starting with the field's path in the file.</summary>
    public IReadOnlyList<string> Errors { get; }
}
