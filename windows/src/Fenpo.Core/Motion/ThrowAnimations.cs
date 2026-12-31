namespace Fenpo.Core.Motion;

/// <summary>
/// The animations a thrown photo can come in with, in the order the user picks from.
/// </summary>
public static partial class ThrowAnimations
{
    /// <summary>
    /// The photo alone; also what an unknown id means (a setting written by a newer Fenpo).
    /// </summary>
    public const string Default = "Glide";

    /// <summary>
    /// Another one each time; none comes again before all have been shown.
    /// </summary>
    public const string Surprise = "Surprise";

    private static readonly Dictionary<string, Func<ThrowFlight, ThrowStage, ThrowShow>> _shows = new()
    {
        [Default] = (flight, stage) => new GlideShow(flight, stage),
        ["Comet"] = (flight, stage) => new CometShow(flight, stage),
        ["Water"] = (flight, stage) => new WaterShow(flight, stage),
        ["Portal"] = (flight, stage) => new PortalShow(flight, stage),
        ["Hole"] = (flight, stage) => new HoleShow(flight, stage),
        ["Lightning"] = (flight, stage) => new LightningShow(flight, stage),
        ["Bubble"] = (flight, stage) => new BubbleShow(flight, stage),
        ["Bloom"] = (flight, stage) => new BloomShow(flight, stage),
        ["Bounce"] = (flight, stage) => new BounceShow(flight, stage),
        ["Plane"] = (flight, stage) => new PlaneShow(flight, stage),
        ["Balloon"] = (flight, stage) => new BalloonShow(flight, stage),
    };

    /// <summary>
    /// Gets the ids: each has its name in the string files (<c>Throw_</c> and the id). <see cref="Surprise"/> is the last.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [.. _shows.Keys, Surprise];

    /// <summary>
    /// Gets the one to show now.
    /// </summary>
    /// <param name="chosen">The user's setting.</param>
    /// <param name="shown">What was shown before, the last one at the end. Keeps what is shown now.</param>
    /// <param name="random">For <see cref="Surprise"/>.</param>
    /// <returns>An id that <see cref="Create"/> knows.</returns>
    public static string Next(string? chosen, List<string> shown, Random random)
    {
        var next = chosen == Surprise ? NextSurprise(shown, random) : chosen is not null && _shows.ContainsKey(chosen) ? chosen : Default;
        shown.Remove(next);
        shown.Add(next);
        return next;
    }

    /// <summary>
    /// Makes one.
    /// </summary>
    /// <param name="id">Its id.</param>
    /// <param name="flight">The way the phone gave it.</param>
    /// <param name="stage">The room it has.</param>
    /// <returns>The show.</returns>
    public static ThrowShow Create(string id, ThrowFlight flight, ThrowStage stage) => _shows.GetValueOrDefault(id, _shows[Default])(flight, stage);

    /// <summary>
    /// Gets the scenes that the user's choice can need (<see cref="ThrowShow.Scene"/>).
    /// </summary>
    /// <param name="chosen">The user's setting.</param>
    /// <returns>Entry points in ThrowScenes.hlsl.</returns>
    public static IReadOnlyList<string> ScenesOf(string? chosen)
    {
        var stage = new ThrowStage(1920, 1080, 340);
        var flight = new ThrowFlight(stage.Width, stage.Height, stage.Card, 0.5, 0, 1);
        return [.. _shows.Where(show => chosen == Surprise || show.Key == chosen).Select(show => show.Value(flight, stage).Scene).OfType<string>()];
    }

    // The photo alone is no surprise.
    private static string NextSurprise(List<string> shown, Random random)
    {
        var all = _shows.Keys.Where(id => id != Default).ToList();
        var left = all.Except(shown).ToList();

        if (left.Count == 0)
        {
            var last = shown[^1];
            shown.Clear();
            shown.Add(last);
            left = [.. all.Where(id => id != last)];
        }

        return left[random.Next(left.Count)];
    }

    // Only the photo, sliding in the way it was thrown.
    private sealed class GlideShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage);

    // The same way with a tail of sparks that stays behind and goes out.
    private sealed class CometShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const int _sparks = 34;
        private const double _life = 620;

        public override string Scene => "Comet";

        public override TimeSpan End => Length + TimeSpan.FromMilliseconds(_life);

        public override void Draw(TimeSpan time, List<ThrowSprite> into)
        {
            for (var i = 0; i < _sparks; i++)
            {
                // Closer together at the start, where the photo is fastest.
                var born = Math.Pow((i + 0.5) / _sparks, 1.6) * Length.TotalMilliseconds * 0.75;
                var age = Part(time, born, born + _life);

                if (age is <= 0 or >= 1)
                {
                    continue;
                }

                var (x, y, _, _) = Flight.At(TimeSpan.FromMilliseconds(born));
                var aside = (Chance(i, 1) - 0.5) * Stage.Card * (0.4 + (0.35 * Out(age)));
                var size = Stage.Card * (0.03 + (0.06 * Chance(i, 2))) * (1 - (0.6 * age));
                into.Add(new ThrowSprite(ThrowShape.Dot, (i % 3) switch { 0 => ThrowInk.Bloom, 1 => ThrowInk.Cream, _ => ThrowInk.Dusk }, x + aside, y + (Stage.Card * (0.2 + (0.25 * age))), size, 0, 1 - (age * age)));
            }
        }
    }

    // Where it stops the logo's five seeds open behind it like a flower and drift away.
    private sealed class BloomShow(ThrowFlight flight, ThrowStage stage) : ThrowShow(flight, stage)
    {
        private const int _petals = 5;
        private const int _loose = 12;

        private double Opens => Length.TotalMilliseconds * 0.62;

        public override TimeSpan End => TimeSpan.FromMilliseconds(Opens + 1500);

        public override void Draw(TimeSpan time, List<ThrowSprite> into)
        {
            var pose = At(time);
            var open = Part(time, Opens, Opens + 620);

            if (open <= 0 || time >= End)
            {
                return;
            }

            var gone = Smooth(Part(time, Opens + 850, Opens + 1500));

            for (var i = 0; i < _petals; i++)
            {
                var turn = (i * 360d / _petals) + (50 * (1 - Out(open))) + (14 * gone);
                var (x, y) = Around(pose, turn, Stage.Card * ((0.44 * Over(open)) + (0.12 * gone)));
                into.Add(new ThrowSprite(ThrowShape.Seed, i % 2 == 0 ? ThrowInk.Bloom : ThrowInk.Dusk, x, y, Stage.Card * 0.56 * Over(open), turn, 1 - gone));
            }

            for (var i = 0; i < _loose; i++)
            {
                var fly = Part(time, Opens + 120, Opens + 1100 + (400 * Chance(i, 3)));

                if (fly is <= 0 or >= 1)
                {
                    continue;
                }

                var turn = (i * 360d / _loose) + (20 * Chance(i, 1));
                var (x, y) = Around(pose, turn, Stage.Card * (0.35 + ((0.5 + (0.35 * Chance(i, 2))) * Out(fly))));
                into.Add(new ThrowSprite(ThrowShape.Seed, i % 2 == 0 ? ThrowInk.Cream : ThrowInk.Bloom, x, y + (Stage.Card * 0.12 * fly * fly), Stage.Card * 0.11, turn + (160 * fly), 1 - (fly * fly)));
            }
        }

        private static (double X, double Y) Around(ThrowPose at, double degrees, double distance)
        {
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
            return (at.X + (sin * distance), at.Y - (cos * distance));
        }
    }

    // Up over its place, down on it, and two smaller jumps like a ball's.
    private sealed class BounceShow : ThrowShow
    {
        private const double _up = 480;

        // Milliseconds of each landing after the way up, and how high it jumps from it.
        private static readonly (double From, double To, double High)[] _jumps = [(_up, 760, 1), (760, 1080, 0.32), (1080, 1280, 0.09)];

        private readonly double _fromX;
        private readonly double _fromY;
        private readonly double _toX;
        private readonly double _floor;
        private readonly double _high;
        private readonly double _fromTurn;

        public BounceShow(ThrowFlight flight, ThrowStage stage)
            : base(flight, stage)
        {
            (_fromX, _fromY, _fromTurn, _) = flight.At(TimeSpan.Zero);
            (_toX, var end, _, _) = flight.At(flight.Length);

            // Low enough to have room above for the jump.
            _floor = Math.Max(end, stage.Height - Math.Min(stage.Height / 2, stage.Card));
            _high = Math.Max(0, Math.Min(stage.Height * 0.32, _floor - (stage.Card / 2)));
        }

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(1400);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(1500);

        public override ThrowPose At(TimeSpan time)
        {
            var ms = time.TotalMilliseconds;
            var part = Part(time, 0, _jumps[^1].To);
            var x = _fromX + ((_toX - _fromX) * (1 - Math.Pow(1 - part, 1.6)));
            var turn = _fromTurn * (1 - Part(time, 0, _jumps[0].To));
            double y;

            if (ms < _up)
            {
                var way = 1 - Math.Pow(1 - Part(time, 0, _up), 2);
                y = _fromY + ((_floor - _high - _fromY) * way);
            }
            else if (ms < _jumps[0].To)
            {
                y = _floor - (_high * (1 - Math.Pow(Part(time, _up, _jumps[0].To), 2)));
            }
            else
            {
                y = _floor;

                foreach (var (from, to, high) in _jumps.Skip(1))
                {
                    var jump = Part(time, from, to);
                    y -= 4 * jump * (1 - jump) * _high * high;
                }
            }

            // Flat for a moment on each landing, less each time.
            var flat = 0d;

            foreach (var (_, to, _) in _jumps)
            {
                flat = Math.Max(flat, (to == _jumps[0].To ? 0.2 : to == _jumps[1].To ? 0.1 : 0.04) * Math.Max(0, 1 - (Math.Abs(ms - to - 20) / 90)));
            }

            return new ThrowPose(x, y + (Stage.Card * 0.3 * flat), turn, 1 + (flat * 0.7), 1 - flat);
        }

        public override void Draw(TimeSpan time, List<ThrowSprite> into)
        {
            for (var landing = 0; landing < 2; landing++)
            {
                var at = _jumps[landing].To;
                var part = Part(time, at, at + 420);

                if (part is <= 0 or >= 1)
                {
                    continue;
                }

                var strength = landing == 0 ? 1 : 0.5;
                var where = At(TimeSpan.FromMilliseconds(at));

                for (var i = 0; i < 10; i++)
                {
                    var side = i % 2 == 0 ? -1 : 1;
                    var far = Stage.Card * (0.3 + ((0.25 + (0.45 * Chance(i, 1))) * strength * Out(part)));
                    var rise = Stage.Card * 0.3 * Chance(i, 2) * strength * 4 * part * (1 - part);
                    into.Add(new ThrowSprite(ThrowShape.Dot, i % 3 == 0 ? ThrowInk.Bloom : ThrowInk.Cream, where.X + (side * far), where.Y + (Stage.Card * 0.3) - rise, Stage.Card * (0.03 + (0.03 * Chance(i, 3))) * (1 - (0.5 * part)), 0, 1 - (part * part)));
                }
            }
        }
    }

    // A paper plane that makes a loop on its way and unfolds into the photo.
    private sealed class PlaneShow : ThrowShow
    {
        private const double _flies = 1350;
        private const double _unfolds = 1250;
        private const int _dots = 26;

        private readonly double _loop;
        private readonly double _side;

        public PlaneShow(ThrowFlight flight, ThrowStage stage)
            : base(flight, stage)
        {
            var from = flight.At(TimeSpan.Zero);
            var to = flight.At(flight.Length);
            _loop = Math.Min(stage.Card * 0.55, Math.Min(stage.Width, stage.Height) * 0.16);

            // Towards the side with more room.
            _side = (from.X + to.X) / 2 > stage.Width / 2 ? -1 : 1;
        }

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(_unfolds + 420);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(_unfolds + 600);

        public override ThrowPose At(TimeSpan time)
        {
            var open = Part(time, _unfolds, Length.TotalMilliseconds);
            var (x, y) = Way(time.TotalMilliseconds);
            var (_, _, turn, _) = Flight.At(Flight.Length);
            var size = 0.15 + (0.85 * Over(open));
            return new ThrowPose(x, y, turn * open, size, size, Math.Min(1, open * 5));
        }

        public override void Draw(TimeSpan time, List<ThrowSprite> into)
        {
            var now = time.TotalMilliseconds;

            for (var i = 0; i < _dots; i++)
            {
                var born = (i + 1) * _flies * 0.9 / _dots;
                var age = Part(time, born + 60, born + 560);

                if (age is > 0 and < 1)
                {
                    var (x, y) = Way(born);
                    into.Add(new ThrowSprite(ThrowShape.Dot, ThrowInk.Cream, x, y, Stage.Card * 0.022, 0, 0.8 * (1 - age)));
                }
            }

            var gone = Part(time, _unfolds, _unfolds + 160);

            if (gone < 1)
            {
                var (x, y) = Way(now);

                // Where it stands at the end its nose keeps the last direction.
                var moving = Math.Min(now, _flies - 40);
                var (beforeX, beforeY) = Way(moving - 8);
                var (afterX, afterY) = Way(moving + 8);
                var heading = Math.Atan2(afterX - beforeX, beforeY - afterY) * 180 / Math.PI;
                into.Add(new ThrowSprite(ThrowShape.Plane, ThrowInk.Cream, x, y, Stage.Card * 0.42, heading, 1 - gone));
            }
        }

        private (double X, double Y) Way(double ms)
        {
            var part = ms / _flies;
            var from = Flight.At(TimeSpan.Zero);
            var to = Flight.At(Flight.Length);
            var way = part >= 1 ? 1 : part <= 0 ? part : (0.55 * part) + (0.45 * Out(part));
            var turn = Smooth(Math.Clamp((part - 0.25) / 0.5, 0, 1)) * 2 * Math.PI;
            return (from.X + ((to.X - from.X) * way) + (_side * _loop * (1 - Math.Cos(turn))), from.Y + ((to.Y - from.Y) * way) - (_loop * Math.Sin(turn)));
        }
    }

    // Hangs on a balloon, rises slowly and drops the last bit when it bursts.
    private sealed class BalloonShow : ThrowShow
    {
        private const double _rises = 2300;
        private const double _tall = 0.78;

        private readonly double _fromX;
        private readonly double _fromY;
        private readonly double _toX;
        private readonly double _toY;
        private readonly double _toTurn;

        public BalloonShow(ThrowFlight flight, ThrowStage stage)
            : base(flight, stage)
        {
            (_fromX, var from, _, _) = flight.At(TimeSpan.Zero);
            (_toX, var to, _toTurn, _) = flight.At(flight.Length);

            // The balloon comes in under the screen as well, and has room above the photo at the end.
            _fromY = from + (stage.Card * _tall);
            _toY = Math.Max(to, Math.Min(stage.Height - (stage.Card / 2), stage.Card * (0.35 + _tall)));
        }

        public override TimeSpan Length { get; } = TimeSpan.FromMilliseconds(_rises + 420);

        public override TimeSpan End { get; } = TimeSpan.FromMilliseconds(_rises + 520);

        public override ThrowPose At(TimeSpan time)
        {
            var part = Part(time, 0, _rises);
            var way = 1 - Math.Pow(1 - part, 2.2);
            var calm = 1 - part;
            var sway = Math.Sin(part * Math.PI * 4) * calm;
            var drop = Part(time, _rises, Length.TotalMilliseconds);
            var lifted = Stage.Card * 0.07 * (1 - Over(drop));
            return new ThrowPose(_fromX + ((_toX - _fromX) * way) + (sway * Stage.Card * 0.12), _fromY + ((_toY - _fromY) * way) - lifted, (sway * 7) + (_toTurn * drop), 1, 1);
        }

        public override void Draw(TimeSpan time, List<ThrowSprite> into)
        {
            var pose = At(time);
            var burst = Part(time, _rises, _rises + 420);

            if (burst <= 0)
            {
                var (sin, cos) = Math.SinCos(pose.Turn * Math.PI / 180);
                var far = Stage.Card * 0.68;
                into.Add(new ThrowSprite(ThrowShape.Balloon, ThrowInk.Bloom, pose.X + (sin * far), pose.Y - (cos * far), Stage.Card * _tall, pose.Turn, 1));
                return;
            }

            if (burst >= 1)
            {
                return;
            }

            var top = _toY - (Stage.Card * 0.8);
            into.Add(new ThrowSprite(ThrowShape.Ring, ThrowInk.Bloom, _toX, top, Stage.Card * (0.35 + (0.45 * Out(burst))), 0, 0.8 * (1 - burst)));

            for (var i = 0; i < 14; i++)
            {
                var (sin, cos) = Math.SinCos((i + Chance(i, 1)) * 2 * Math.PI / 14);
                var far = Stage.Card * (0.12 + ((0.3 + (0.25 * Chance(i, 2))) * Out(burst)));
                into.Add(new ThrowSprite(i % 3 == 0 ? ThrowShape.Dot : ThrowShape.Seed, i % 3 == 0 ? ThrowInk.Cream : ThrowInk.Bloom, _toX + (sin * far), top - (cos * far) + (Stage.Card * 0.25 * burst * burst), Stage.Card * (i % 3 == 0 ? 0.03 : 0.08), (i * 57) + (220 * burst), 1 - (burst * burst)));
            }
        }
    }
}
