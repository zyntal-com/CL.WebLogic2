using CL.WebLogic.Localization.Services;

namespace CL.WebLogic.Client.Services;

/// <summary>
/// The client's own failure messages, looked up as <c>client.{key}</c> in the text localizer. Only texts the localizer
/// has are sent; the client keeps its English for the rest.
/// </summary>
internal static class ClientTexts
{
    private static readonly string[] Keys =
        ["saveFailed", "timeout", "failed", "actionFailed", "dashboardReloaded", "dashboardFailed", "passkeyFailed", "networkError", "requestFailed"];

    /// <summary>The texts of the current culture by client key, or null when there are none.</summary>
    public static IReadOnlyDictionary<string, string>? Localized(IWebTextLocalizer? localizer)
    {
        if (localizer is null)
            return null;
        Dictionary<string, string>? texts = null;
        foreach (var key in Keys)
        {
            var name = "client." + key;
            var text = localizer.GetText(name);
            if (text != name && !string.IsNullOrEmpty(text))
                (texts ??= new Dictionary<string, string>(StringComparer.Ordinal))[key] = text;
        }
        return texts;
    }

    /// <summary>A cache key that differs when the texts do.</summary>
    public static string Key(IReadOnlyDictionary<string, string>? texts) =>
        texts is null ? "" : string.Join('\u001f', texts.Select(t => t.Key + '\u001e' + t.Value));
}
