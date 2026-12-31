using Fenpo.Core.Motion;

namespace Fenpo.Core.Tests.Motion;

public sealed class ThrowAnimationsTests
{
    private static readonly ThrowStage _stage = new(1920, 1040, 340);

    public static TheoryData<string, double, double, double> Throws()
    {
        var data = new TheoryData<string, double, double, double>();

        foreach (var id in ThrowAnimations.All.Where(id => id != ThrowAnimations.Surprise))
        {
            data.Add(id, 0.5, 0, 3);
            data.Add(id, 0, -80, 8);
            data.Add(id, 1, 80, 0.5);
            data.Add(id, 0.2, 35, 8);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Throws))]
    public void ThePhotoComesFromBelowAndRestsWholeInsideTheScreen(string id, double x, double angle, double speed)
    {
        foreach (var stage in new[] { _stage, new ThrowStage(1080, 1840, 340), new ThrowStage(1366, 720, 340), new ThrowStage(300, 300, 340) })
        {
            var show = Create(id, stage, x, angle, speed);

            var start = show.At(TimeSpan.Zero);
            Assert.True(start.Y >= stage.Height || start.Opacity == 0);

            foreach (var time in new[] { show.Length, show.End, TimeSpan.FromMinutes(1) })
            {
                var end = show.At(time);
                Assert.Equal(1, end.ScaleX, 2);
                Assert.Equal(1, end.ScaleY, 2);
                Assert.Equal(1, end.Opacity);
                Assert.InRange(end.Turn, -4, 4);
                Assert.InRange(end.X, Math.Min(150, stage.Width / 2), Math.Max(stage.Width - 150, stage.Width / 2));
                Assert.InRange(end.Y, Math.Min(150, stage.Height / 2), Math.Max(stage.Height - 150, stage.Height / 2));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Throws))]
    public void NothingJumpsAndNoShapeIsLeftBehind(string id, double x, double angle, double speed)
    {
        var show = Create(id, _stage, x, angle, speed);
        var sprites = new List<ThrowSprite>();
        var before = show.At(TimeSpan.Zero);

        Assert.True(show.End >= show.Length);
        Assert.True(show.End < TimeSpan.FromSeconds(3));

        for (var ms = 0; ms <= show.End.TotalMilliseconds; ms += 4)
        {
            var time = TimeSpan.FromMilliseconds(ms);
            var pose = show.At(time);
            Assert.InRange(Math.Abs(pose.X - before.X) + Math.Abs(pose.Y - before.Y), 0, 60);
            Assert.InRange(pose.Opacity, 0, 1);
            before = pose;
            sprites.Clear();
            show.Draw(time, sprites);
            Assert.InRange(sprites.Count, 0, 40);
            Assert.All(sprites, s =>
            {
                Assert.InRange(s.Opacity, 0, 1);
                Assert.True(double.IsFinite(s.X) && double.IsFinite(s.Y) && double.IsFinite(s.Turn));
                Assert.InRange(s.Size, 0, _stage.Card);
            });
        }

        sprites.Clear();
        show.Draw(show.End, sprites);
        Assert.Empty(sprites);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("FromANewerFenpo")]
    public void AnUnknownOneIsThePhotoAlone(string? chosen) => Assert.Equal(ThrowAnimations.Default, ThrowAnimations.Next(chosen, [], new Random(1)));

    [Fact]
    public void ASurpriseShowsAllOfThemBeforeOneComesAgain()
    {
        var random = new Random(7);
        var shown = new List<string>();
        var all = ThrowAnimations.All.Except([ThrowAnimations.Surprise, ThrowAnimations.Default]).Order().ToList();
        var last = ThrowAnimations.Next("Bloom", shown, random);
        var first = Enumerable.Range(0, all.Count - 1).Select(_ => ThrowAnimations.Next(ThrowAnimations.Surprise, shown, random)).ToList();
        Assert.Equal(all, first.Append(last).Order());

        for (var i = 0; i < 100; i++)
        {
            last = shown[^1];
            Assert.NotEqual(last, ThrowAnimations.Next(ThrowAnimations.Surprise, shown, random));
        }
    }

    private static ThrowShow Create(string id, ThrowStage stage, double x, double angle, double speed) => ThrowAnimations.Create(id, new ThrowFlight(stage.Width, stage.Height, stage.Card, x, angle, speed), stage);
}
