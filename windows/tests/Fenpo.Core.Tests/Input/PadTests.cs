using Fenpo.Core.Input;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Input;

public sealed class PadTests
{
    [Fact]
    public void ButtonsBecomeXInputsBits()
    {
        Assert.Equal(0x1000, PadReport.From(new PadState { Buttons = (uint)PadButton.A }).Buttons);
        Assert.Equal(0x8000 | 0x0001 | 0x0010, PadReport.From(new PadState { Buttons = (uint)(PadButton.Y | PadButton.Up | PadButton.Start) }).Buttons);

        // Every bit the phone knows has its own, and nothing else gets through.
        Assert.Equal(0xF7FF, PadReport.From(new PadState { Buttons = uint.MaxValue }).Buttons);
    }

    [Fact]
    public void SticksAndTriggersStayInTheirRange()
    {
        var report = PadReport.From(new PadState { LeftX = 1, LeftY = -1, RightX = 900, RightY = float.NaN, LeftTrigger = -3, RightTrigger = float.PositiveInfinity });

        Assert.Equal((32767, -32767, 32767, 0), (report.LeftX, report.LeftY, report.RightX, report.RightY));
        Assert.Equal((0, 255), (report.LeftTrigger, report.RightTrigger));
    }

    [Fact]
    public void OnlyARestingControllerIsNotHeld()
    {
        Assert.False(PadReport.IsHeld(new PadState()));
        Assert.True(PadReport.IsHeld(new PadState { Buttons = (uint)PadButton.B }));
        Assert.True(PadReport.IsHeld(new PadState { RightX = 0.2f }));
    }

    [Fact]
    public void AKeyGoesDownOnceAndUpOnce()
    {
        var keys = new PadKeys([]);

        Assert.Equal([(0x20, true)], keys.Take(new PadState { Buttons = (uint)PadButton.A }));
        Assert.Empty(keys.Take(new PadState { Buttons = (uint)PadButton.A }));
        Assert.Equal([(0x20, false)], keys.Take(new PadState()));
    }

    [Fact]
    public void TheLeftStickWalksAndTheTriggersClick()
    {
        var keys = new PadKeys([]);

        Assert.Equal([('W', true), ('D', true)], keys.Take(new PadState { LeftX = 0.7f, LeftY = 0.7f }).OrderByDescending(k => k.Key).Select(k => ((char)k.Key, k.Down)));
        Assert.Contains((PadKeys.MouseLeft, true), keys.Take(new PadState { RightTrigger = 1 }));
        Assert.Equal([(PadKeys.MouseLeft, false)], keys.LetGo());
    }

    [Fact]
    public void AKeyOfTwoPartsStaysDownWhileOneHoldsIt()
    {
        var keys = new PadKeys([new(PadPart.B, 0x20)]);

        keys.Take(new PadState { Buttons = (uint)(PadButton.A | PadButton.B) });

        Assert.Empty(keys.Take(new PadState { Buttons = (uint)PadButton.B }));
        Assert.Equal([(0x20, false)], keys.Take(new PadState()));
    }

    [Fact]
    public void ChoicesOutOfRangeAreLeftOut()
    {
        var keys = new PadKeys([new(PadPart.A, 9000), new((PadPart)77, 5), new(PadPart.X, 0)]);

        Assert.Equal([(0x20, true)], keys.Take(new PadState { Buttons = (uint)(PadButton.A | PadButton.X) }));
    }

    [Fact]
    public void ThePointerRestsNearTheMiddleAndGoesTheStickWay()
    {
        Assert.Equal((0, 0), PadKeys.Pointer(new PadState { RightX = 0.1f }));
        var (x, y) = PadKeys.Pointer(new PadState { RightX = 0, RightY = 1 });
        Assert.Equal(0, x);
        Assert.Equal(-1500, y, 1f);
        Assert.True(PadKeys.Pointer(new PadState { RightX = 0.5f }).X < 500);
    }

    [Fact]
    public void EveryPartHasAKeyOfItsOwnChoice() => Assert.Equal(Enum.GetValues<PadPart>().Order(), PadKeys.Own.Select(c => c.Part).Order());
}
