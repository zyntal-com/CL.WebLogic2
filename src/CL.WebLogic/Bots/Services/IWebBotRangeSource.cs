using System.Net;

namespace CL.WebLogic.Bots.Services;

/// <summary>Downloads a crawler operator's published IP ranges (replaceable in tests).</summary>
public interface IWebBotRangeSource
{
    /// <summary>The networks listed at <paramref name="url"/>; throws when the download or the file fails.</summary>
    Task<IReadOnlyList<IPNetwork>> FetchAsync(string url, CancellationToken cancellationToken);
}
