using Fenpo.Core.Input;

namespace Fenpo.Core.Tests.Input;

public sealed class ScreenEdgeTests
{
    private static readonly ScreenArea[] _screens = [new(0, 0, 1920, 1080), new(1920, 200, 3200, 920)];

    [Fact]
    public void PushingAgainstTheEdgeLeavesAtThatHeight()
    {
        var edge = new ScreenEdge();
        Assert.Null(edge.Move(PhoneSide.Right, _screens, 3199, 560, false, At(0)));
        Assert.Null(edge.Move(PhoneSide.Right, _screens, 3259, 560, false, At(10)));
        Assert.Equal(0.5, edge.Move(PhoneSide.Right, _screens, 3269, 560, false, At(20)));
        Assert.Null(edge.Move(PhoneSide.Right, _screens, 3269, 560, false, At(30)));
    }

    [Fact]
    public void ALongPauseOrTurningBackStartsOver()
    {
        var edge = new ScreenEdge();
        Assert.Null(edge.Move(PhoneSide.Left, _screens, -100, 500, false, At(0)));
        Assert.Null(edge.Move(PhoneSide.Left, _screens, -100, 500, false, At(900)));
        Assert.Null(edge.Move(PhoneSide.Left, _screens, 30, 500, false, At(910)));
        Assert.Null(edge.Move(PhoneSide.Left, _screens, -100, 500, false, At(920)));
        Assert.NotNull(edge.Move(PhoneSide.Left, _screens, -100, 500, false, At(930)));
    }

    [Theory]
    [InlineData(PhoneSide.None, 9000, 560, false)]
    [InlineData(PhoneSide.Left, 9000, 560, false)]
    [InlineData(PhoneSide.Right, 9000, 100, false)]
    [InlineData(PhoneSide.Right, 9000, 560, true)]
    [InlineData(PhoneSide.Right, 1930, 100, false)]
    public void OtherwiseTheMouseStays(PhoneSide side, int x, int y, bool button) => Assert.Null(new ScreenEdge().Move(side, _screens, x, y, button, At(0)));

    [Fact]
    public void ItComesBackInsideTheEdge()
    {
        Assert.Equal((3195, 200), ScreenEdge.Back(PhoneSide.Right, _screens, 0));
        Assert.Equal((4, 1079), ScreenEdge.Back(PhoneSide.Left, _screens, 3));
    }

    private static TimeSpan At(int milliseconds) => TimeSpan.FromSeconds(100) + TimeSpan.FromMilliseconds(milliseconds);
}
