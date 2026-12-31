using Fenpo.Core.Input;

namespace Fenpo.Core.Tests.Input;

public sealed class DeviceLayoutTests
{
    // One screen in the middle, one of the same size at its left, and an upright, higher one at its right.
    private static readonly ScreenArea _left = new(-1920, 0, 0, 1080);
    private static readonly ScreenArea _main = new(0, 0, 1920, 1080);
    private static readonly ScreenArea _tall = new(1920, -400, 3000, 1520);
    private static readonly ScreenArea[] _desk = [_left, _main, _tall];

    // A phone is 324 x 648 here, a tablet 972 x 648 and a PC 1920 x 1080.
    private static readonly DeviceLayout _empty = DeviceLayout.Of("me", _desk, []);

    [Fact]
    public void ADroppedDeviceSticksToTheNearestEdge()
    {
        var layout = _empty.Put("phone", PlacedKind.Phone, 3100, 700);

        Assert.Equal(new ScreenArea(3000, 700, 3324, 1348), layout.Find("phone")?.Area);
        Assert.Equal([ScreenSide.Right], layout.SidesOf("phone"));
        var exit = Assert.Single(layout.ExitsOf("me", Everyone));
        Assert.Equal(("phone", _tall, ScreenSide.Right, 700, 1348), (exit.To, exit.From, exit.Side, exit.Start, exit.End));
    }

    [Theory]
    [InlineData(500, -900, ScreenSide.Top)]
    [InlineData(500, 1300, ScreenSide.Bottom)]
    [InlineData(-2600, 300, ScreenSide.Left)]
    [InlineData(500, 850, ScreenSide.Bottom)] // Dropped onto a screen.
    public void EverySideWorks(int left, int top, ScreenSide side) => Assert.Contains(side, _empty.Put("phone", PlacedKind.Phone, left, top).SidesOf("phone"));

    [Fact]
    public void InANotchItTouchesTwoScreens()
    {
        // Above the main screen, against the higher one.
        var layout = _empty.Put("phone", PlacedKind.Phone, 1610, -640);

        Assert.Equal([ScreenSide.Left, ScreenSide.Top], layout.SidesOf("phone"));
        Assert.Equal([(ScreenSide.Top, 1596, 1920), (ScreenSide.Left, -400, 0)], layout.ExitsOf("me", Everyone).Select(e => (e.Side, e.Start, e.End)));
    }

    [Fact]
    public void NearlyInLineBecomesInLine() => Assert.Equal(_tall.Top, _empty.Put("phone", PlacedKind.Phone, 3000, -420).Find("phone")?.Area.Top);

    [Fact]
    public void NothingCoversAnythingWhereverItIsDropped()
    {
        var random = new Random(7);

        for (var round = 0; round < 60; round++)
        {
            var layout = _empty;

            foreach (var (id, kind) in new[] { ("a", PlacedKind.Phone), ("b", PlacedKind.Tablet), ("c", PlacedKind.Pc), ("d", PlacedKind.Pc), ("e", PlacedKind.Phone), ("a", PlacedKind.Phone), ("c", PlacedKind.Pc) })
            {
                layout = layout.Put(id, kind, random.Next(-5000, 6000), random.Next(-3000, 4000));
            }

            ScreenArea[] all = [.. _desk, .. layout.Devices.Select(d => d.Area)];
            Assert.Equal(5, layout.Devices.Count);
            Assert.All(all, one => Assert.DoesNotContain(all, other => other != one && one.Overlaps(other)));
            Assert.All(layout.Devices.Where(d => d.Kind != PlacedKind.Pc), d => Assert.NotEmpty(layout.SidesOf(d.DeviceId)));
            Assert.Equal(layout.Places, DeviceLayout.Of("me", _desk, layout.Places).Places);
        }
    }

    [Fact]
    public void WithoutAScreenDevicesFindAnotherEdgeAndComeBack()
    {
        var layout = _empty.Put("phone", PlacedKind.Phone, 3100, 700);
        var alone = DeviceLayout.Of("me", [_main], layout.Places);

        Assert.Equal([ScreenSide.Right], alone.SidesOf("phone"));
        Assert.Equal(1920, alone.Find("phone")?.Area.Left);
        Assert.Equal(layout.Places, DeviceLayout.Of("me", _desk, layout.Places).Places);
        Assert.Empty(DeviceLayout.Of("me", [], layout.Places).Devices);
    }

    [Fact]
    public void TheMouseGoesFromPcToPcAndPastOneThatIsAway()
    {
        var layout = Row("a", "me", "b", "c");

        Assert.Equal(["a", "b"], To(layout, "me", Everyone));
        Assert.Equal(["a", "c"], To(layout, "me", (id, _) => id != "b"));
        Assert.Equal(["me", "c"], To(layout, "b", Everyone));
        Assert.Equal(["b"], To(layout, "c", Everyone));
        Assert.Equal(["me"], To(layout, "c", (id, _) => id != "b"));
        Assert.Empty(layout.ExitsOf("x", Everyone));
        Assert.Empty(layout.ExitsOf("me", (_, _) => false));
    }

    [Fact]
    public void ADeviceMayTakeTheMouseAtSomeSidesOnly()
    {
        var layout = _empty.Put("phone", PlacedKind.Phone, 1610, -640);

        Assert.Equal([ScreenSide.Left], layout.ExitsOf("me", (_, side) => side is ScreenSide.Left or ScreenSide.Right).Select(e => e.Side));
    }

    [Fact]
    public void APhoneStandsAtThisPcOnly()
    {
        var layout = Row("me", "b").Put("phone", PlacedKind.Phone, 9000, 200);

        Assert.NotEmpty(layout.SidesOf("phone"));
        Assert.DoesNotContain("phone", To(layout, "b", Everyone));
    }

    [Fact]
    public void WhatLeanedOnAMovedPcStaysReachable()
    {
        var layout = Row("me", "b", "c").Put("b", PlacedKind.Pc, 0, -2000);

        Assert.Contains(ScreenSide.Top, layout.SidesOf("b"));
        Assert.Equal(["b", "c"], To(layout, "me", Everyone).Order());
        Assert.Equal(["b", "c"], layout.Devices.Select(d => d.DeviceId));
        Assert.Equal(["c"], layout.Without("b").Devices.Select(d => d.DeviceId));
    }

    [Fact]
    public void TheArrowKeysGoAllTheWayAround()
    {
        var layout = DeviceLayout.Of("me", [_main], []).Put("phone", PlacedKind.Phone, 1920, 200);
        var sides = new List<ScreenSide>();

        foreach (var to in new[] { ScreenSide.Top, ScreenSide.Left, ScreenSide.Bottom, ScreenSide.Right })
        {
            for (var step = 0; step < 100; step++)
            {
                layout = layout.Step("phone", to);
            }

            sides.AddRange(layout.SidesOf("phone"));
        }

        Assert.Equal(4, sides.Distinct().Count());
        Assert.Same(layout, layout.Step("x", ScreenSide.Top));
    }

    [Fact]
    public void AStepIsSmallAndGoesTheRightWay()
    {
        var before = _empty.Put("phone", PlacedKind.Phone, 3000, 500);
        var after = before.Step("phone", ScreenSide.Bottom);

        Assert.InRange(after.Find("phone")!.Area.Top - before.Find("phone")!.Area.Top, 1, 200);
        Assert.Equal(3000, after.Find("phone")!.Area.Left);
    }

    [Fact]
    public void TheOldSideAndRowAreTakenOver()
    {
        var layout = DeviceLayout.FromBefore("me", _desk, ScreenSide.Right, [("phone", PlacedKind.Phone), ("second", PlacedKind.Phone)], ["a", "me", "b", "c"]);
        var ways = layout.ExitsOf("me", Everyone);

        Assert.Equal(5, layout.Devices.Count);
        Assert.Equal([ScreenSide.Left], layout.SidesOf("a"));
        Assert.All(new[] { "phone", "second", "b" }, id => Assert.Contains(ways, w => w.To == id && w.Side == ScreenSide.Right));
        Assert.Contains("c", To(layout, "b", Everyone));
        Assert.Empty(DeviceLayout.FromBefore("me", _desk, ScreenSide.None, [("phone", PlacedKind.Phone)], []).Devices);
        Assert.Equal([ScreenSide.Left], DeviceLayout.FromBefore("me", _desk, ScreenSide.Left, [("phone", PlacedKind.Phone)], ["me"]).SidesOf("phone"));
    }

    [Fact]
    public void TheNearestPartOfASideIsTaken()
    {
        ScreenExit[] exits = [new("a", _main, ScreenSide.Right, 0, 100, default), new("b", _main, ScreenSide.Right, 500, 600, default), new("c", _main, ScreenSide.Left, 250, 300, default)];

        Assert.Equal("a", DeviceLayout.Nearest(exits, ScreenSide.Right, 250)?.To);
        Assert.Equal("b", DeviceLayout.Nearest(exits, ScreenSide.Right, 599)?.To);
        Assert.Null(DeviceLayout.Nearest(exits, ScreenSide.Top, 0));
    }

    private static bool Everyone(string id, ScreenSide side) => true;

    private static DeviceLayout Row(params string[] row) => DeviceLayout.FromBefore("me", _desk, ScreenSide.None, [], row);

    private static IEnumerable<string> To(DeviceLayout layout, string from, Func<string, ScreenSide, bool> takes) => layout.ExitsOf(from, takes).Select(e => e.To).Distinct();

    [Fact]
    public void ALayoutSaysWhatADeviceLiesAgainst()
    {
        ScreenArea[] screens = [new(-1920, 0, 0, 1080), new(0, 0, 1920, 1080), new(1920, -420, 3000, 1500)];
        var layout = DeviceLayout.Of("me", screens, []).Put("phone", PlacedKind.Phone, 3000, 900).Put("tablet", PlacedKind.Tablet, 400, 1080)
            .Put("pc", PlacedKind.Pc, -3840, 0).Put("other", PlacedKind.Pc, -5760, 0);

        Assert.Equal(new PlacedAt("me", 2, ScreenSide.Right, 1), layout.Against("phone"));
        Assert.Equal(new PlacedAt("me", 1, ScreenSide.Bottom, 0), layout.Against("tablet"));
        Assert.Equal(new PlacedAt("me", 0, ScreenSide.Left, 0), layout.Against("pc"));
        Assert.Equal(new PlacedAt("pc", -1, ScreenSide.Left, 0), layout.Against("other"));
        Assert.Null(layout.Against("unknown"));
    }
}
