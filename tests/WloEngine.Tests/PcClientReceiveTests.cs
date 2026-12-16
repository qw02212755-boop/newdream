using WloEngine.Protocol;
using Xunit;

namespace WloEngine.Tests;

public class PcClientReceiveTests
{
    private sealed class SplitStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], cancellationToken);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(100)]
    public async Task TwoFramesAndCleanEnd(int chunk)
    {
        using var stream = new SplitStream(Convert.FromHexString("59E9AFADACAF59E9ACAD52"), chunk);
        Assert.Equal(new byte[] { 1, 2 }, await PcClientReceive.ReadAsync(stream, default));
        Assert.Equal(new byte[] { 255 }, await PcClientReceive.ReadAsync(stream, default));
        Assert.Null(await PcClientReceive.ReadAsync(stream, default));
    }

    [Theory]
    [InlineData("59")]
    [InlineData("59E9AFADAC")]
    [InlineData("59E9ADACAC")]
    public async Task Truncated(string hex)
    {
        using var s = new MemoryStream(Convert.FromHexString(hex));
        await Assert.ThrowsAsync<EndOfStreamException>(() => PcClientReceive.ReadAsync(s, default).AsTask());
    }

    [Theory]
    [InlineData("0000ACAD")]
    [InlineData("59E9ADAD")]
    public async Task RejectUnknownOrEmpty(string hex)
    {
        using var s = new MemoryStream(Convert.FromHexString(hex));
        await Assert.ThrowsAsync<InvalidDataException>(() => PcClientReceive.ReadAsync(s, default).AsTask());
    }

    [Fact]
    public async Task Cancelled()
    {
        using var s = new MemoryStream(new byte[4]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PcClientReceive.ReadAsync(s, new CancellationToken(true)).AsTask());
    }
}
