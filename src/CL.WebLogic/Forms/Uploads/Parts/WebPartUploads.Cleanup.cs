using System.Globalization;
using CL.WebLogic.Configuration.Models;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>What is over goes, and what is left is counted.</summary>
public sealed partial class WebPartUploads
{
    /// <summary>Deletes what is over, without waiting for the next upload to start.</summary>
    internal void Sweep()
    {
        lock (_starting)
        {
            if (Directory.Exists(Folder))
                CleanAndCount(_config.Current.Forms, "");
        }
    }

    /// <summary>Clears what is over and adds up what the rest may take: together, and for one visitor.</summary>
    private (long All, long Own, int OwnFiles) CleanAndCount(FormsConfig config, string visitor)
    {
        long all = 0, own = 0;
        var ownFiles = 0;
        var now = Now;
        foreach (var folder in EnsureFolder().EnumerateDirectories())
        {
            if (UploadFolder().Match(folder.Name) is not { Success: true } name || !long.TryParse(name.Groups["size"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                continue; // not ours, whatever its age
            var state = name.Groups["state"].Value;
            var last = folder.LastWriteTimeUtc;
            if (state == Gone || IsCancelled(folder.FullName) || last.AddMinutes(config.PartUploadLifetimeMinutes) < now
                || (state == Waiting && IsAbandoned(folder, size, now - last, config)))
            {
                Discard(folder.FullName, Path.ChangeExtension(folder.FullName, Gone));
                continue;
            }
            all += size;
            if (name.Groups["visitor"].Value == visitor)
            {
                own += size;
                ownFiles++;
            }
        }
        return (all, own, ownFiles);
    }

    // Without a byte, sent or on its way, a reservation costs nothing to make, so it lasts only briefly.
    private static bool IsAbandoned(DirectoryInfo folder, long size, TimeSpan quiet, FormsConfig config)
    {
        var idle = TimeSpan.FromMinutes(config.PartUploadIdleMinutes);
        if (quiet <= TimeSpan.FromMinutes(Math.Min(UnstartedMinutes, config.PartUploadIdleMinutes)))
            return false;
        return quiet > idle ? !IsWhole(folder, size) : !HasStarted(folder);
    }

    private static bool HasStarted(DirectoryInfo folder)
    {
        try
        {
            return folder.EnumerateFiles().Any(f => f.Name is not (ClosedFile or CancelledFile));
        }
        catch (IOException)
        {
            return true; // changing at this moment
        }
    }

    private static bool IsWhole(DirectoryInfo folder, long size)
    {
        try
        {
            return folder.EnumerateFiles().Where(f => f.Name.All(char.IsAsciiDigit)).Sum(f => f.Length) == size;
        }
        catch (IOException)
        {
            return true; // changing at this moment, so somebody is at it
        }
    }
}
