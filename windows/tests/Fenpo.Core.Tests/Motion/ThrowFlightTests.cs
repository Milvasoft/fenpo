using Fenpo.Core.Motion;

namespace Fenpo.Core.Tests.Motion;

public sealed class ThrowFlightTests
{
    [Fact]
    public void APhotoComesInBelowTheScreenWhereItLeftThePhone()
    {
        var (x, y, _, _) = new ThrowFlight(1920, 1040, 300, 0.25, 0, 3).At(TimeSpan.Zero);

        Assert.Equal(480, x, 1);
        Assert.Equal(1190, y, 1);
    }

    [Fact]
    public void ThrownStraightUpItStaysInItsColumn()
    {
        var flight = new ThrowFlight(1920, 1040, 300, 0.5, 0, 3);

        var (x, y, turn, scale) = flight.At(flight.Length);

        Assert.Equal(960, x, 1);
        Assert.InRange(y, 150, 700);
        Assert.Equal(0, turn, 3);
        Assert.Equal(1, scale, 3);
    }

    [Fact]
    public void ItGoesWhereItWasThrown()
    {
        var left = new ThrowFlight(1920, 1040, 300, 0.5, -30, 3);
        var right = new ThrowFlight(1920, 1040, 300, 0.5, 30, 3);

        Assert.True(left.At(left.Length).X < 800);
        Assert.True(right.At(right.Length).X > 1100);
    }

    [Fact]
    public void AFasterOneFliesFurtherInLessTime()
    {
        var slow = new ThrowFlight(1920, 1040, 300, 0.5, 0, 1);
        var fast = new ThrowFlight(1920, 1040, 300, 0.5, 0, 7);

        Assert.True(fast.Length < slow.Length);
        Assert.True(fast.At(fast.Length).Y < slow.At(slow.Length).Y);
    }

    [Theory]
    [InlineData(0, -80, 8)]
    [InlineData(1, 80, 8)]
    [InlineData(-4, 400, 900)]
    [InlineData(double.NaN, double.PositiveInfinity, double.NaN)]
    public void ItAlwaysEndsInsideTheScreen(double x, double angle, double speed)
    {
        var flight = new ThrowFlight(1366, 720, 300, x, angle, speed);

        var end = flight.At(TimeSpan.FromSeconds(5));

        Assert.InRange(end.X, 150, 1216);
        Assert.InRange(end.Y, 150, 570);
    }
}
