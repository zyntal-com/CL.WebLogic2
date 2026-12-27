using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// Large files that arrive in parts, before the form they belong to is sent. Parts are files in a folder; who may start one
/// is in a protected grant in the rendered form (<see cref="WebPartGrant"/>), and what an upload
/// may be is in a protected ticket the client holds. Nothing here decides whether a file is acceptable: that is
/// <see cref="WebUploadChecker"/>, first on the name and size, then on the first part, then on the whole file with the form.
/// <para>
/// An upload's folder is <c>{id}-{size}-{visitor}.parts</c> while it takes parts. Whoever ends that, a form or a cancellation,
/// first has to create the file <c>closed</c> in it, which only one can, also between servers; the folder is then renamed, so
/// a part that is still on its way finds no place: <c>.taken</c> belongs to one form, <c>.gone</c> only waits to be deleted.
/// Folders and files with other names are never touched.
/// </para>
/// </summary>
public sealed partial class WebPartUploads
{
    /// <summary>Tickets of finished uploads are posted under the field's name plus this.</summary>
    public const string TicketSuffix = "__parts";

    private const string Purpose = "CL.WebLogic.Forms.PartUploads.v1";
    private const string Waiting = ".parts";
    private const string Taken = ".taken";
    private const string Gone = ".gone";
    private const string ClosedFile = "closed";
    private const string CancelledFile = "cancelled";
    private const int TakeTries = 10;
    private const int UnstartedMinutes = 5; // a reservation for which nothing has come yet

    private readonly IDataProtector _protector;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;
    private readonly byte[] _fallbackKey = RandomNumberGenerator.GetBytes(32);
    private readonly Lock _starting = new();

    /// <summary>Creates the service.</summary>
    public WebPartUploads(IDataProtectionProvider protection, WebLogicConfigHolder config, TimeProvider? time = null, IHostEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(protection);
        _protector = protection.CreateProtector(Purpose);
        _grants = protection.CreateProtector(GrantPurpose);
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
        _defaultFolder = DefaultFolder(environment?.ContentRootPath ?? AppContext.BaseDirectory);
    }

    /// <summary>
    /// Starts an upload. Null when the waiting uploads already hold too much to add the file, or, with
    /// <paramref name="ownLimit"/>, when one visitor has started all that one gets. Starting takes nothing from the room that
    /// everybody shares: only parts that are here do (<see cref="KeepAsync"/>), so starting without sending blocks nobody else. <paramref name="largestPart"/> is what the part route takes:
    /// its limit is set at startup, so a part size raised while running waits for the restart.
    /// </summary>
    internal (string Ticket, WebPartTicket Upload)? Start(WebRequestContext request, string form, string field, string name, long size, int largestPart, out bool ownLimit)
    {
        var config = _config.Current.Forms;
        var visitor = Visitor(request);
        var upload = new WebPartTicket(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), form, field, name, size, Math.Min(config.UploadPartBytes, largestPart),
            Owner(request), Now.AddMinutes(config.PartUploadLifetimeMinutes).Ticks, visitor);
        lock (_starting) // counting and reserving belong together
        {
            var (held, own, files) = CleanAndCount(config, visitor);
            Counted(held);
            // One file always fits, so the size limit never makes a field's own MaxBytes impossible.
            ownLimit = files >= config.PartUploadMaxWaitingPerVisitor || (files > 0 && own + size > config.PartUploadMaxWaitingBytesPerVisitor);
            if (ownLimit || held + _arriving + size > config.PartUploadMaxWaitingBytes)
                return null;
            CreatePrivate(PathOf(upload, Waiting));
        }
        return (_protector.Protect(JsonSerializer.Serialize(upload)), upload);
    }

    /// <summary>The upload a ticket stands for; null when it is not ours, not this visitor's, or has expired. It may be taken or gone.</summary>
    internal WebPartTicket? Open(WebRequestContext request, string? ticket)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 8192)
            return null;
        try
        {
            var upload = JsonSerializer.Deserialize<WebPartTicket>(_protector.Unprotect(ticket));
            return upload is not null && upload.Expires > _time.GetUtcNow().UtcTicks && upload.Owner == Owner(request) ? upload : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>As <see cref="Open"/>, and null as well when it takes no parts any more: cancelled, or taken by a form.</summary>
    internal WebPartTicket? Read(WebRequestContext request, string? ticket) =>
        Open(request, ticket) is { } upload && IsWaiting(upload) ? upload : null;

    /// <summary>The numbers of the parts that are here.</summary>
    internal IReadOnlyList<int> Received(WebPartTicket upload) => Received(upload, PathOf(upload, Waiting));

    /// <summary>
    /// A part is on its way: a slow connection does not count as an upload nobody goes on with. A marker says so while the
    /// request lasts. <see cref="Arrived"/> ends it.
    /// </summary>
    internal (DateTime LastActive, string Marker) Arriving(WebPartTicket upload, int index)
    {
        var folder = PathOf(upload, Waiting);
        var before = Directory.GetLastWriteTimeUtc(folder);
        var marker = index >= 0 && index < upload.Count ? $"{PartOf(folder, index)}.{Guid.NewGuid():N}.tmp" : "";
        if (marker.Length > 0)
            Quietly(() => new FileStream(marker, PartFileOptions()).Dispose());
        Quietly(() => Directory.SetLastWriteTimeUtc(folder, Now));
        return (before, marker);
    }

    /// <summary>The request is over. One that brought nothing new does not keep the reservation alive.</summary>
    internal void Arrived(WebPartTicket upload, (DateTime LastActive, string Marker) arrival, bool broughtNew)
    {
        if (arrival.Marker.Length > 0)
            Quietly(() => File.Delete(arrival.Marker));
        if (!broughtNew) // after the marker: deleting it changes the folder's time
            Quietly(() => Directory.SetLastWriteTimeUtc(PathOf(upload, Waiting), arrival.LastActive));
    }

    /// <summary>Whether part <paramref name="index"/> is here.</summary>
    internal bool Has(WebPartTicket upload, int index) => index >= 0 && index < upload.Count && IsHere(upload, PathOf(upload, Waiting), index);

    /// <summary>Keeps a part. It gets its name when it is complete, so a broken connection never leaves half a part behind.</summary>
    internal async Task<WebPartOutcome> KeepAsync(WebPartTicket upload, int index, IFormFile part, CancellationToken cancellationToken)
    {
        if (index < 0 || index >= upload.Count || part.Length != upload.LengthOf(index))
            return WebPartOutcome.NotKept;
        var path = PartOf(PathOf(upload, Waiting), index);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        var claimed = 0L;
        try
        {
            // A part that is here already takes no more room.
            if (!IsHere(upload, PathOf(upload, Waiting), index))
            {
                if (!Claim(part.Length))
                    return WebPartOutcome.NoRoom;
                claimed = part.Length;
            }
            await using (var target = new FileStream(temp, PartFileOptions()))
                await part.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
            return WebPartOutcome.Kept;
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return WebPartOutcome.NotKept; // cancelled, or taken by a form, meanwhile
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && IsHere(upload, PathOf(upload, Waiting), index))
        {
            return WebPartOutcome.Kept; // the same part twice at the same moment: the other one is in place
        }
        finally
        {
            Quietly(() => File.Delete(temp));
            Settle(claimed);
            // Cancelled while this part was being written: an open file can keep the folder from going, so go on with it now.
            if (IsCancelled(PathOf(upload, Waiting)))
                Discard(PathOf(upload, Waiting), PathOf(upload, Gone));
        }
    }

    /// <summary>
    /// Takes a finished upload for one form: from here on nobody can change a part, cancel it or use it in another form.
    /// Null while parts are missing, and when another form has it. <see cref="Release"/> or <see cref="RemoveTaken"/> ends it.
    /// </summary>
    internal async Task<IFormFile?> TakeAsync(WebPartTicket upload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (from, to) = (PathOf(upload, Waiting), PathOf(upload, Taken));
        if (Received(upload, from).Count != upload.Count || !Close(from))
            return null; // not complete, cancelled, or another form was faster
        for (var attempt = 1; !Rename(from, to); attempt++)
        {
            // Where open files hold a folder: a part sent twice may still be on its way to the disk.
            if (attempt == TakeTries)
            {
                Reopen(from);
                return null;
            }
            try
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Reopen(from); // not taken after all
                throw;
            }
        }
        Quietly(() => Directory.SetLastWriteTimeUtc(to, Now)); // its form gets the full time, however long it waited
        if (Received(upload, to).Count == upload.Count)
            return new WebPartFormFile(upload, [.. Enumerable.Range(0, upload.Count).Select(i => PartOf(to, i))]);
        Release(upload);
        return null;
    }

    /// <summary>The form was refused: the upload waits for the next try. False when a file of it is still being read.</summary>
    internal bool Release(WebPartTicket upload)
    {
        var folder = PathOf(upload, Waiting);
        if (!Rename(PathOf(upload, Taken), folder))
            return false;
        Reopen(folder); // last, so nobody gets it half way
        return true;
    }

    /// <summary>The form is done with the file.</summary>
    internal void RemoveTaken(WebPartTicket upload) => Discard(PathOf(upload, Taken), PathOf(upload, Gone));

    /// <summary>Forgets an upload that no form has taken.</summary>
    internal void Remove(WebPartTicket upload)
    {
        if (Close(PathOf(upload, Waiting)))
            Discard(PathOf(upload, Waiting), PathOf(upload, Gone));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private bool IsWaiting(WebPartTicket upload) => PathOf(upload, Waiting) is var path && Directory.Exists(path) && !File.Exists(Path.Combine(path, ClosedFile));

    /// <summary>Ends the taking of parts. True for exactly one caller; false as well when the folder is not there.</summary>
    private static bool Close(string folder)
    {
        try
        {
            new FileStream(Path.Combine(folder, ClosedFile), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Reopen(string folder) => Quietly(() => File.Delete(Path.Combine(folder, ClosedFile)));

    private static bool IsCancelled(string folder) => File.Exists(Path.Combine(folder, CancelledFile));

    private static IReadOnlyList<int> Received(WebPartTicket upload, string folder) => [.. Enumerable.Range(0, upload.Count).Where(i => IsHere(upload, folder, i))];

    private static bool IsHere(WebPartTicket upload, string folder, int index) =>
        new FileInfo(PartOf(folder, index)) is { Exists: true } part && part.Length == upload.LengthOf(index);

    private string PathOf(WebPartTicket upload, string state) =>
        Path.Combine(Folder, $"{upload.Id}-{upload.Size.ToString(CultureInfo.InvariantCulture)}-{upload.Visitor}{state}");

    private static string PartOf(string folder, int index) => Path.Combine(folder, index.ToString(CultureInfo.InvariantCulture));

    private static string Owner(WebRequestContext request) => $"{request.Security.TenantId}/{request.Identity.UserId}";

    /// <summary>Whose limit an upload counts against: the user, or the address of somebody who is not signed in. Keyed, as it stands in a folder's name.</summary>
    private string Visitor(WebRequestContext request)
    {
        var config = _config.Current;
        var who = request.Identity.IsAuthenticated ? "user:" + Owner(request) : "ip:" + ClientAddressKey.For(request.Security.ClientIp, config.Security.RateLimits.Ipv6PrefixLength);
        var key = config.Security.Audit.IpHashKey is { Length: > 0 } configured ? Encoding.UTF8.GetBytes(configured) : _fallbackKey;
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(who)).AsSpan(0, 8));
    }

    /// <summary>
    /// Renames the folder away first, so nothing can use it from that moment, and then empties it. Where an open file prevents
    /// the renaming, the mark does the same, and the part that is being written or the next clean-up finishes it.
    /// </summary>
    private static void Discard(string folder, string gone)
    {
        if (folder != gone)
        {
            Quietly(() => new FileStream(Path.Combine(folder, CancelledFile), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose());
            if (!Rename(folder, gone))
                return;
        }
        // Only what was put here by us, and the folder only when it is empty then.
        Quietly(() =>
        {
            foreach (var file in Directory.EnumerateFiles(gone))
                if (UploadFile().IsMatch(Path.GetFileName(file)))
                    File.Delete(file);
            Directory.Delete(gone);
        });
    }

    private static bool Rename(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // a file is open, or it is not there any more
        }
    }

    private static void Quietly(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use, or already gone; the next clean-up tries again.
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{32}-(?<size>[0-9]{1,19})-(?<visitor>[0-9a-f]{16})(?<state>\.parts|\.taken|\.gone)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UploadFolder();

    [GeneratedRegex(@"\A(?:closed|cancelled|[0-9]{1,10}(?:\.[0-9a-f]{32}\.tmp)?)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UploadFile();
}
