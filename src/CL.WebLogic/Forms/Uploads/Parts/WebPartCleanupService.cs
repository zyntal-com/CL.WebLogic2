using CL.WebLogic.Hosting.Services;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// Deletes expired and abandoned uploads at startup and every few minutes, so visitors' files do not stay on a quiet site.
/// </summary>
internal sealed class WebPartCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly WebPartUploads _uploads;
    private readonly IWebLogicContext _context;

    public WebPartCleanupService(WebPartUploads uploads, IWebLogicContext context)
    {
        _uploads = uploads;
        _context = context;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                _uploads.Sweep();
            }
            catch (Exception ex)
            {
                // Never stop the host over a folder; the next round tries again.
                _context.Logger.Warning("Forms: could not clean up uploads in parts: " + ex.Message);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
