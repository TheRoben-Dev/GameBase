using System.Text;
using App.Protocol;

namespace App.Tests.Unit;

public class ProtocolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MemoryStream Raw(int length, string body) =>
        new([.. BitConverter.GetBytes(length), .. Encoding.UTF8.GetBytes(body)]);

    private static Task<Request?> Read(Stream s) => Frames.ReadAsync(s, ProtocolJson.Default.Request, ProtocolInfo.MaxRequestBytes, Ct);

    [Fact]
    public async Task Messages_round_trip_and_the_end_is_clean()
    {
        var s = new MemoryStream();
        await Frames.WriteAsync<Request>(s, new LaunchGame("sim:1") { Seq = 3 }, ProtocolJson.Default.Request, Ct);
        await Frames.WriteAsync<Request>(s, new SimControl(null) { Seq = 4 }, ProtocolJson.Default.Request, Ct);
        s.Position = 0;
        Assert.Equal(new LaunchGame("sim:1") { Seq = 3 }, await Read(s));
        Assert.Equal(new SimControl(null) { Seq = 4 }, await Read(s));
        Assert.Null(await Read(s));
    }

    [Theory]
    [InlineData(-1, "{}")]
    [InlineData(0, "")]
    [InlineData(int.MaxValue, "{}")]
    [InlineData(ProtocolInfo.MaxRequestBytes + 1, "{}")]
    [InlineData(50, "{}")]
    [InlineData(2, "{}")]
    [InlineData(4, "null")]
    [InlineData(17, """{"type":"format"}""")]
    [InlineData(21, """{"type":"launchGame"}""")]
    [InlineData(35, """{"type":"launchGame","gameId":null}""")]
    public async Task Bad_frames_are_rejected(int length, string body) =>
        await Assert.ThrowsAsync<ProtocolException>(() => Read(Raw(length, body)));

    [Fact]
    public async Task A_cut_header_is_rejected() =>
        await Assert.ThrowsAsync<ProtocolException>(() => Read(new MemoryStream([1, 0])));
}
