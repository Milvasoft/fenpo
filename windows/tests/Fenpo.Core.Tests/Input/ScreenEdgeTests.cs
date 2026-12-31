using Fenpo.Core.Input;

namespace Fenpo.Core.Tests.Input;

public sealed class ScreenEdgeTests
{
    // One screen, and a higher one at its right.
    private static readonly ScreenArea _main = new(0, 0, 1920, 1080);
    private static readonly ScreenArea _tall = new(1920, -400, 3000, 1520);
    private static readonly ScreenArea[] _screens = [_main, _tall];

    // At the lower half of the tall screen's right side, and above the main one.
    private static readonly ScreenExit _right = new("phone", _tall, ScreenSide.Right, 560, 1520, new ScreenArea(3000, 560, 3500, 1560));
    private static readonly ScreenExit _top = new("tablet", _main, ScreenSide.Top, 0, 900, new ScreenArea(-100, -700, 900, 0));
    private static readonly ScreenExit[] _exits = [_right, _top];

    [Fact]
    public void ThePointerLeavesOnceItIsPushedOn()
    {
        var edge = new ScreenEdge();

        Assert.Null(Move(edge, 2990, 1060, 2999, 1060, 0));
        Assert.Null(Move(edge, 2999, 1060, 3059, 1060, 10));
        var crossing = Move(edge, 2999, 1060, 3069, 1060, 20);
        Assert.Same(_right, crossing?.Exit);
        Assert.Equal(0.5, crossing!.At);
        Assert.Null(Move(edge, 2999, 1060, 3069, 1060, 30));
    }

    [Fact]
    public void ItLeavesAtTheTopToo()
    {
        var crossing = Move(new ScreenEdge(), 400, 0, 400, -200, 0);

        Assert.Equal("tablet", crossing?.Exit.To);
        Assert.Equal(0.5, crossing!.At);
    }

    [Fact]
    public void SlowPushesAndMovesAwayStartAgain()
    {
        var edge = new ScreenEdge();

        Assert.Null(Move(edge, 2999, 1060, 3099, 1060, 0));
        Assert.Null(Move(edge, 2999, 1060, 3099, 1060, 900));
        Assert.Null(Move(edge, 2999, 1060, 2900, 1060, 910));
        Assert.Null(Move(edge, 2999, 1060, 3099, 1060, 920));
        Assert.Null(Move(edge, 2999, 1060, 2999, 1100, 925));
        Assert.NotNull(Move(edge, 2999, 1100, 3099, 1100, 930));
    }

    [Theory]
    [InlineData(2999, 300, 9000, 300, false)] // Above the phone nothing stands.
    [InlineData(0, 500, -9000, 500, false)]
    [InlineData(1000, 0, 1000, -9000, false)] // Beside the tablet.
    [InlineData(1919, 500, 2300, 500, false)] // On to the next screen.
    [InlineData(2999, 1060, 9000, 1060, true)] // Dragging something.
    [InlineData(9999, 9999, 9000, 1060, false)]
    public void OtherwiseTheMouseStays(int fromX, int fromY, int x, int y, bool button) => Assert.Null(new ScreenEdge().Move(_exits, _screens, fromX, fromY, x, y, button, At(0)));

    [Fact]
    public void InACornerTheHarderPushCounts()
    {
        ScreenExit[] both = [new("a", _main, ScreenSide.Top, 0, 1920, default), new("b", _main, ScreenSide.Left, 0, 1080, default)];

        Assert.Equal("b", new ScreenEdge().Move(both, _screens, 0, 0, -300, -200, false, At(0))?.Exit.To);
        Assert.Equal("a", new ScreenEdge().Move(both, _screens, 0, 0, -200, -300, false, At(0))?.Exit.To);
        Assert.Equal("a", new ScreenEdge().Move([both[0]], _screens, 0, 0, -300, -200, false, At(0))?.Exit.To);
    }

    [Fact]
    public void ItComesBackInsideThePartItLeft()
    {
        Assert.Equal((2995, 1060), _right.Back(0.5));
        Assert.Equal((2995, 1519), _right.Back(1));
        Assert.Equal((0, 4), _top.Back(0));
        Assert.Equal((400, 4), _top.Back(double.NaN));
        Assert.Equal((2995, 1040), _right.Middle());
    }

    [Fact]
    public void TheOutermostScreensAreFound()
    {
        Assert.Equal([_main], ScreenEdge.Outermost(_screens, ScreenSide.Left));
        Assert.Equal([_tall], ScreenEdge.Outermost(_screens, ScreenSide.Right));
        Assert.Equal([_tall], ScreenEdge.Outermost(_screens, ScreenSide.Top));
        Assert.Equal([_tall], ScreenEdge.Outermost(_screens, ScreenSide.Bottom));
        Assert.Empty(ScreenEdge.Outermost([], ScreenSide.Top));
    }

    private static EdgeCrossing? Move(ScreenEdge edge, int fromX, int fromY, int x, int y, int milliseconds) => edge.Move(_exits, _screens, fromX, fromY, x, y, false, At(milliseconds));

    private static TimeSpan At(int milliseconds) => TimeSpan.FromSeconds(100) + TimeSpan.FromMilliseconds(milliseconds);
}
