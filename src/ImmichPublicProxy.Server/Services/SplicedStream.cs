namespace ImmichPublicProxy.Server.Services;

/// <summary>Reads <paramref name="head"/> and then <paramref name="tail"/>, or only a part of that, without buffering.</summary>
public sealed class SplicedStream(byte[] head, Stream tail, long skip = 0, long? length = null) : Stream
{
    private int _headAt;
    private long _skip = skip;
    private long _left = length ?? long.MaxValue;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        while (buffer.Length > 0 && _left > 0)
        {
            var read = await ReadNextAsync(buffer, ct);
            if (read == 0) return 0;

            var skipped = (int)Math.Min(_skip, read);
            _skip -= skipped;
            var kept = (int)Math.Min(read - skipped, _left);
            if (kept == 0) continue;
            if (skipped > 0) buffer.Slice(skipped, kept).CopyTo(buffer);
            _left -= kept;
            return kept;
        }
        return 0;
    }

    private async ValueTask<int> ReadNextAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_headAt == head.Length) return await tail.ReadAsync(buffer, ct);
        var count = Math.Min(buffer.Length, head.Length - _headAt);
        head.AsMemory(_headAt, count).CopyTo(buffer);
        _headAt += count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask DisposeAsync()
    {
        await tail.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tail.Dispose();
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use ReadAsync");
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
