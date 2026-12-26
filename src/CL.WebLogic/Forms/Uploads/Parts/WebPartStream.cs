namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>Reads the parts of an upload as one file, without copying them together first.</summary>
internal sealed class WebPartStream : Stream
{
    private readonly IReadOnlyList<string> _parts;
    private readonly int _partBytes;
    private long _position;
    private FileStream? _open;
    private int _openIndex = -1;

    public WebPartStream(IReadOnlyList<string> parts, int partBytes, long length)
    {
        _parts = parts;
        _partBytes = partBytes;
        Length = length;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    // Asking for nothing gets nothing: only a read that had room and got nothing means that a part is gone.
    public override int Read(Span<byte> buffer) => !buffer.IsEmpty && Current() is { } part ? Moved(part.Read(buffer)) : 0;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        !buffer.IsEmpty && Current() is { } part ? Moved(await part.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) : 0;

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        _ => Length + offset
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _open?.Dispose();
        base.Dispose(disposing);
    }

    private FileStream? Current()
    {
        if (_position >= Length)
            return null;
        var index = (int)(_position / _partBytes);
        if (index != _openIndex)
        {
            _open?.Dispose();
            _open = new FileStream(_parts[index], FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            _openIndex = index;
        }
        var within = _position % _partBytes;
        if (_open!.Position != within)
            _open.Position = within;
        return _open;
    }

    private int Moved(int read)
    {
        // The parts were complete when the file was accepted; a missing byte now means somebody removed them.
        if (read == 0)
            throw new EndOfStreamException("A part of the upload is no longer there.");
        _position += read;
        return read;
    }
}
