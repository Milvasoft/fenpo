using Fenpo.Core.SystemWindows;

namespace Fenpo.Core.Tests.SystemWindows;

public sealed class SystemWireTests
{
    [Fact]
    public void APlaceArrives()
    {
        var bytes = SystemWire.Cursor(-1920, 540);

        Assert.True(SystemWire.TryReadHeader(bytes, out var request, out var length));
        Assert.Equal((SystemRequest.Cursor, bytes.Length - SystemWire.HeaderSize), (request, length));
        Assert.Equal((-1920, 540), SystemWire.ReadCursor(bytes.AsSpan(SystemWire.HeaderSize)));
    }

    [Fact]
    public void AnAreaArrives()
    {
        var area = new SystemArea(-3840, -200, 0, 1960, true);
        var bytes = SystemWire.Look(area);

        Assert.True(SystemWire.TryReadHeader(bytes, out var request, out var length));
        Assert.Equal((SystemRequest.Look, bytes.Length - SystemWire.HeaderSize), (request, length));
        Assert.Equal(area, SystemWire.ReadArea(bytes.AsSpan(SystemWire.HeaderSize)));
    }

    [Fact]
    public void AnAnswerArrives()
    {
        var look = new SystemLook(SystemSight.New, 3840, 2160, 0x1_0000_0004);

        Assert.Equal(look, SystemWire.ReadAnswer(SystemWire.Answer(look)));
    }

    [Theory]
    [InlineData(SystemRequest.Input, 40, true)]
    [InlineData(SystemRequest.Input, 40 * 1024, true)]
    [InlineData(SystemRequest.Input, 40 * 1025, false)]
    [InlineData(SystemRequest.Input, 39, false)]
    [InlineData(SystemRequest.Input, 0, false)]
    [InlineData(SystemRequest.Input, -40, false)]
    [InlineData(SystemRequest.Cursor, 9, false)]
    [InlineData(SystemRequest.Look, 16, false)]
    [InlineData((SystemRequest)0, 0, false)]
    [InlineData((SystemRequest)4, 8, false)]
    public void OnlyWhatIsKnownIsRead(SystemRequest request, int length, bool read)
    {
        var header = new byte[SystemWire.HeaderSize];
        SystemWire.WriteHeader(header, request, length);

        Assert.Equal(read, SystemWire.TryReadHeader(header, out _, out _));
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, true)]
    [InlineData(0, 0, 0, 1080, false)]
    [InlineData(0, 100, 1920, 50, false)]
    [InlineData(0, 0, 16385, 10, false)]
    [InlineData(int.MinValue, 0, int.MaxValue, 10, false)]
    public void AnAreaIsAScreen(int left, int top, int right, int bottom, bool valid) => Assert.Equal(valid, new SystemArea(left, top, right, bottom, false).IsValid);
}
