using System.Numerics;
using Fenpo.Core.Motion;

namespace Fenpo.Core.Tests.Motion;

public sealed class ShapeAnimationTests
{
    private readonly ShapeAnimation _logo = ShapeAnimation.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "logo-animation.json")));

    [Fact]
    public void ReadsTheLogoFromBackToFront()
    {
        Assert.Equal((512f, 512f, 60d, 118d), (_logo.Width, _logo.Height, _logo.FrameRate, _logo.FrameCount));
        Assert.Equal([0xE8577E, 0xFFF6F0, 0x1B1F3B, 0x1B1F3B, 0x1B1F3B, 0x1B1F3B, 0x1B1F3B], _logo.Layers.Select(layer => layer.Color));
    }

    [Fact]
    public void EndsOnTheLogo()
    {
        // design/logo/svg/1-cekirdek.svg at 8x: shell from 24 to 488, fruit of radius 168, seeds a fifth of a turn apart.
        var shell = Outline(_logo.Layers[0], _logo.LastFrame);
        Assert.Equal((24f, 488f), (shell.Min(point => point.X), shell.Max(point => point.X)));
        var fruit = Outline(_logo.Layers[1], _logo.LastFrame);
        Assert.Equal((88f, 424f), (fruit.Min(point => point.Y), fruit.Max(point => point.Y)));
        Assert.Equal([0d, 72, 144, 216, 288], _logo.Layers.Skip(2).Select(layer => Math.Round(layer.RotationAt(_logo.LastFrame) % 360, 3)));
    }

    [Fact]
    public void KeepsKeyframesAndEasesBetweenThem()
    {
        var seed = _logo.Layers[^1];
        Assert.Equal(255.506, seed.RotationAt(73), 3);
        Assert.Equal(259.816, seed.RotationAt(75), 3);
        Assert.InRange(seed.RotationAt(74), 255.507, 259.815);
        Assert.Equal(248, seed.RotationAt(0), 3);
    }

    [Fact]
    public void RefusesWhatItCannotDraw()
    {
        Assert.Throws<FormatException>(() => ShapeAnimation.Parse("""{"w":1,"h":1,"fr":60,"ip":0,"op":2,"layers":[{"ty":4,"ip":0,"ks":{},"shapes":[{"it":[{"ty":"st"}]}]}]}"""));
    }

    [Fact]
    public void PlaysOnceAndRestsOnTheLogo()
    {
        Assert.Equal(new LogoPlayback(0, 1, false), LogoPlayback.At(_logo, TimeSpan.Zero, waiting: false));
        Assert.Equal(60, LogoPlayback.At(_logo, TimeSpan.FromSeconds(1), waiting: false).Frame, 6);
        Assert.Equal(new LogoPlayback(117, 1, true), LogoPlayback.At(_logo, TimeSpan.FromSeconds(5), waiting: false));
    }

    [Fact]
    public void WaitingStartsLateRestsFadesAndRepeats()
    {
        LogoPlayback At(double milliseconds) => LogoPlayback.At(_logo, LogoPlayback.WaitDelay + TimeSpan.FromMilliseconds(milliseconds), waiting: true);

        Assert.Equal(0, LogoPlayback.At(_logo, TimeSpan.FromMilliseconds(200), waiting: true).Opacity);
        Assert.Equal(30, At(500).Frame, 6);
        Assert.Equal((117d, 1d), (At(2500).Frame, At(2500).Opacity));
        Assert.Equal(0.5, At(1950 + 700 + 150).Opacity, 6);
        Assert.Equal(30, At(2950 + 500).Frame, 6);
    }

    private static Vector2[] Outline(ShapeLayer layer, double frame)
    {
        var points = new Vector2[1 + (3 * layer.VertexCount)];
        layer.OutlineAt(frame, points);
        return points;
    }
}
