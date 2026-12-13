namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// A seekable, read-only view of a cloud object that fetches only the bytes being read. Azure and S3 hand back network
/// streams that cannot seek, so a player's range request would otherwise be answered with the whole file.
/// </summary>
/// <param name="length">the object's size in bytes</param>
/// <param name="fetch">opens the bytes <c>[from, from + count)</c> of the object</param>
public sealed class WorkIqRangeStream(long length, Func<long, long, CancellationToken, Task<Stream>> fetch, long window = WorkIqRangeStream.Window) : Stream
{
    /// <summary>The most one request to the store asks for: a player that stops early wastes no more than this.</summary>
    public const long Window = 4 * 1024 * 1024;

    private Stream? _part;
    private long _position, _partEnd;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var to = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => length + offset };
        if (to < 0) throw new IOException("Seek before the start of the file.");
        if (to != _position) Close(ref _part);
        return _position = to;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0 || _position >= length) return 0;
        if (_part == null || _position >= _partEnd)
        {
            Close(ref _part);
            var count = Math.Min(window, length - _position);
            _part = await fetch(_position, count, cancellationToken);
            _partEnd = _position + count;
        }
        var n = await _part.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _partEnd - _position)], cancellationToken);
        // a short answer must not pass as the end of the file
        if (n == 0) throw new IOException("The store returned fewer bytes than the file holds.");
        _position += n;
        return n;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) Close(ref _part);
        base.Dispose(disposing);
    }

    private static void Close(ref Stream? s)
    {
        s?.Dispose();
        s = null;
    }
}
