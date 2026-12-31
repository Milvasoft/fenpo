namespace Fenpo.Core.Motion;

/// <content>
/// The animations whose surroundings the graphics card draws. The moments here and in ThrowScenes.hlsl belong together.
/// </content>
public static partial class ThrowAnimations
{
    // Breaks through a surface at the lower edge; the screen ripples.
    private sealed class WaterShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        public override string Scene => "Water";

        public override TimeSpan End => TimeSpan.FromMilliseconds(Math.Max(1500, Length.TotalMilliseconds + 900));
    }

    // A ring of light opens where the photo will stay, and it comes out of the depth behind it.
    private sealed class PortalShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const double _comes = 500;

        public override string Scene => "Portal";

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(1250);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(1750);

        public override ThrowPose At(TimeSpan time)
        {
            var (x, y, turn, _) = Flight.At(Flight.Length);
            var part = Part(time, _comes, Length.TotalMilliseconds);
            var size = 0.04 + (0.96 * Over(part));
            return new ThrowPose(x, y, turn - (150 * (1 - Out(part))), size, size, Math.Min(1, part * 8));
        }
    }

    // Falls around a black hole that ends with a flash and gives it back.
    private sealed class HoleShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const double _falls = 1300;
        private const double _back = 1380;
        private const double _small = 0.10;

        public override string Scene => "Hole";

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(1760);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(2050);

        public override ThrowPose At(TimeSpan time)
        {
            var from = Flight.At(TimeSpan.Zero);
            var to = Flight.At(Flight.Length);
            var fall = Part(time, 0, _falls);
            var back = Part(time, _back, Length.TotalMilliseconds);
            var far = 1 - (fall * fall * (3 - (2 * fall)));
            var (sin, cos) = Math.SinCos(2.6 * Math.PI * fall * fall);
            var (x, y) = (from.X - to.X, from.Y - to.Y);
            var size = back > 0 ? _small + ((1 - _small) * Over(back)) : _small + ((0.72 - _small) * Math.Pow(far, 0.7));
            var turn = back > 0 ? to.Turn - (90 * (1 - Out(back))) : from.Turn + (470 * fall * fall);

            // Between the two nothing of it is seen.
            var seen = back > 0 ? Math.Min(1, back * 8) : 1 - Part(time, _falls - 90, _falls);
            return new ThrowPose(to.X + (((x * cos) - (y * sin)) * far), to.Y + (((x * sin) + (y * cos)) * far), turn, size, size, seen);
        }
    }

    // Three strikes from the lower edge; the last leaves the photo behind.
    private sealed class LightningShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const double _strikes = 540;

        public override string Scene => "Lightning";

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(980);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(1450);

        public override ThrowPose At(TimeSpan time)
        {
            var (x, y, turn, _) = Flight.At(Flight.Length);
            var size = 1 + (0.14 * (1 - Out(Part(time, _strikes, Length.TotalMilliseconds))));
            return new ThrowPose(x, y, turn, size, size, Part(time, _strikes, _strikes + 30));
        }
    }

    // Rises in a soap bubble that bursts.
    private sealed class BubbleShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const double _rises = 2000;
        private const double _small = 0.80;

        public override string Scene => "Bubble";

        // The burst takes the last 340 ms.
        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(_rises + 340);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(_rises + 690);

        public override ThrowPose At(TimeSpan time)
        {
            var from = Flight.At(TimeSpan.Zero);
            var to = Flight.At(Flight.Length);
            var part = Part(time, 0, _rises);
            var way = 1 - Math.Pow(1 - part, 2.2);
            var sway = Math.Sin(part * Math.PI * 3.5) * (1 - part);
            var free = Over(Part(time, _rises, Length.TotalMilliseconds));
            var size = _small + ((1 - _small) * free);
            return new ThrowPose(from.X + ((to.X - from.X) * way) + (sway * Stage.Card * 0.16), from.Y + ((to.Y - from.Y) * way) - (Stage.Card * 0.04 * (1 - free) * way), (sway * 9) + (to.Turn * free), size, size);
        }
    }
}
