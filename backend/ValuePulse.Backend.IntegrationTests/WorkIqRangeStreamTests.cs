using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>Cloud stores cannot seek their network streams; range requests read through this instead.</summary>
public sealed class WorkIqRangeStreamTests
{
    private static readonly byte[] Data = Enumerable.Range(0, 1000).Select(i => (byte)(i % 251)).ToArray();

    /// <summary>A fake object store that records what was asked for; each answer is a stream that cannot seek.</summary>
    private static (WorkIqRangeStream Stream, List<(long From, long Count)> Asked) Open(long window = 300)
    {
        var asked = new List<(long, long)>();
        var stream = new WorkIqRangeStream(Data.Length, (from, count, _) =>
        {
            asked.Add((from, count));
            return Task.FromResult<Stream>(new Forward(new MemoryStream(Data, (int)from, (int)count)));
        }, window);
        return (stream, asked);
    }

    [Fact]
    public async Task A_seek_fetches_from_that_byte_only()
    {
        var (s, asked) = Open();
        Assert.True(s.CanSeek);
        Assert.Equal(1000, s.Length);
        Assert.Empty(asked);

        s.Seek(700, SeekOrigin.Begin);
        var buffer = new byte[100];
        await s.ReadExactlyAsync(buffer);

        Assert.Equal(Data[700..800], buffer);
        Assert.Equal([(700L, 300L)], asked);
    }

    [Fact]
    public async Task The_whole_file_is_read_in_bounded_requests()
    {
        var (s, asked) = Open();
        var all = new MemoryStream();
        await s.CopyToAsync(all);

        Assert.Equal(Data, all.ToArray());
        Assert.Equal([(0L, 300L), (300L, 300L), (600L, 300L), (900L, 100L)], asked);
    }

    [Fact]
    public void Synchronous_readers_get_the_same_bytes()
    {
        var (s, _) = Open();
        s.Position = 990;
        var buffer = new byte[64];

        Assert.Equal(10, s.Read(buffer, 0, buffer.Length));
        Assert.Equal(Data[990..], buffer[..10]);
        Assert.Equal(0, s.Read(buffer, 0, buffer.Length));
    }

    [Fact]
    public async Task A_truncated_answer_is_an_error_not_a_shorter_file()
    {
        var s = new WorkIqRangeStream(100, (_, _, _) => Task.FromResult<Stream>(new MemoryStream(new byte[40])));

        await Assert.ThrowsAsync<IOException>(() => s.CopyToAsync(new MemoryStream()));
    }

    private sealed class Forward(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
