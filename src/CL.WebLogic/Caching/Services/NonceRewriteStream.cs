using System.Text;
using CL.WebLogic.Security.Headers;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Write-only stream that replaces one nonce with another of the same length on the way through. Decides at the
/// first write whether to rewrite at all; holds back the few bytes that could be the start of a nonce split
/// across writes until the next write or <see cref="FinishAsync"/>.
/// </summary>
internal sealed class NonceRewriteStream : Stream
{
    private readonly Stream _inner;
    private readonly Func<CspNonceProvider.NonceSwap?> _decide;
    private bool _decided;
    private byte[]? _old;
    private byte[]? _new;
    private byte[] _carry = [];

    /// <summary>Creates the stream; <paramref name="decide"/> runs once, at the first write.</summary>
    public NonceRewriteStream(Stream inner, Func<CspNonceProvider.NonceSwap?> decide)
    {
        _inner = inner;
        _decide = decide;
    }

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (!Rewriting())
        {
            _inner.Write(buffer);
            return;
        }
        var (data, ready) = Process(buffer);
        _inner.Write(data, 0, ready);
    }

    /// <inheritdoc/>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <inheritdoc/>
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!Rewriting())
        {
            await _inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            return;
        }
        var (data, ready) = Process(buffer.Span);
        await _inner.WriteAsync(data.AsMemory(0, ready), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the bytes held back at the end.</summary>
    public async Task FinishAsync(CancellationToken cancellationToken)
    {
        if (_carry.Length == 0)
            return;
        var rest = _carry;
        _carry = [];
        await _inner.WriteAsync(rest, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override void Flush() => _inner.Flush();

    /// <inheritdoc/>
    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    private bool Rewriting()
    {
        if (!_decided)
        {
            _decided = true;
            if (_decide() is { } swap)
                (_old, _new) = (Encoding.ASCII.GetBytes(swap.Old), Encoding.ASCII.GetBytes(swap.New));
        }
        return _old is not null;
    }

    // Carry + buffer, with every whole occurrence replaced; returns how many leading bytes can be written now.
    private (byte[] Data, int Ready) Process(ReadOnlySpan<byte> buffer)
    {
        var old = _old!;
        var data = new byte[_carry.Length + buffer.Length];
        _carry.CopyTo(data, 0);
        buffer.CopyTo(data.AsSpan(_carry.Length));

        var resume = 0;
        for (var at = data.AsSpan().IndexOf(old); at >= 0; at = data.AsSpan(resume).IndexOf(old) is var next and >= 0 ? resume + next : -1)
        {
            _new!.CopyTo(data, at);
            resume = at + old.Length;
        }

        // The last old.Length - 1 bytes may begin a nonce that the next write completes (never re-scan a replacement).
        var ready = Math.Max(resume, data.Length - (old.Length - 1));
        _carry = data[ready..];
        return (data, ready);
    }
}
