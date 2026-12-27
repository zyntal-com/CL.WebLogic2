namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// The room everybody shares (<c>Forms.PartUploadMaxWaitingBytes</c>) is taken by bytes that have been sent, never by a
/// started upload alone. What is on disk is not counted again for every part: the last count plus what was let in since is
/// at least what is there, until it is counted again.
/// </summary>
public sealed partial class WebPartUploads
{
    private static readonly TimeSpan CountAgainAfter = TimeSpan.FromSeconds(5); // other servers write to a shared folder too

    // Guarded by _starting.
    private long _held;
    private long _arriving;
    private DateTime _countedAt;

    private void Counted(long held) => (_held, _countedAt) = (held, Now);

    /// <summary>Takes room for a part that is about to be written; <see cref="Settle"/> ends it.</summary>
    private bool Claim(long bytes)
    {
        lock (_starting)
        {
            var max = _config.Current.Forms.PartUploadMaxWaitingBytes;
            // Counted again before a refusal, so room that has become free is found at once.
            if (Now - _countedAt > CountAgainAfter || _held + _arriving + bytes > max)
                Counted(CleanAndCount(_config.Current.Forms, "").Held);
            if (_held + _arriving + bytes > max)
                return false;
            _arriving += bytes;
            return true;
        }
    }

    // Written or not, it counts as held until the next count: too much for a moment rather than too little.
    private void Settle(long bytes)
    {
        lock (_starting)
        {
            _arriving -= bytes;
            _held += bytes;
        }
    }
}
