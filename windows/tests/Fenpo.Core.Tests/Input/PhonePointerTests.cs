using Fenpo.Core.Input;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Input;

public sealed class PhonePointerTests
{
    private static readonly ScreenArea[] _screens = [new(0, 0, 1920, 1080)];
    private static readonly ScreenExit[] _exits = [new("phone", _screens[0], ScreenSide.Right, 0, 1080, new ScreenArea(1920, 0, 2400, 1080))];
    private readonly PhonePointer _pointer = new();

    [Fact]
    public void ItLeavesOverTheEdgeOnceThePhoneSaysYes()
    {
        Assert.False(Push(out var leaves));
        Assert.Equal("phone", leaves?.Exit.To);
        Assert.Equal(0.5, leaves!.At);
        Assert.Equal(PointerPlace.Asked, _pointer.Place);

        Assert.False(Move(1900, 500, 1910, 500));
        Assert.Empty(_pointer.Take());
        Assert.True(_pointer.Begin());
        Assert.False(_pointer.Begin());
        Assert.True(Move(1925, 510, 1919, 500));
        Assert.True(Move(1920, 505, 1919, 500));

        var move = Assert.Single(_pointer.Take()).Move;
        Assert.Equal((7f, 15f), (move.Dx, move.Dy));
        Assert.Empty(_pointer.Take());
    }

    [Fact]
    public void ButtonsAndTheWheelComeInOrder()
    {
        OnPhone();
        Move(1929, 500, 1919, 500);
        Assert.True(Mouse(MouseAction.Left, down: true));
        Move(1919, 520, 1919, 500);
        Assert.True(Mouse(MouseAction.Left, down: false));
        Assert.True(Mouse(MouseAction.Wheel, notches: -2));

        Assert.Equal(
            [PhoneInput.ActionOneofCase.Move, PhoneInput.ActionOneofCase.Button, PhoneInput.ActionOneofCase.Move, PhoneInput.ActionOneofCase.Button, PhoneInput.ActionOneofCase.Scroll],
            _pointer.Take().Select(i => i.ActionCase));
        Mouse(MouseAction.Wheel, notches: -2);
        Assert.Equal(2f, _pointer.Take()[0].Scroll.Dy);
    }

    [Fact]
    public void WhatWentDownOnThePcComesUpThere()
    {
        Push(out _);
        Assert.False(Key(0x57, down: true));
        Mouse(MouseAction.Right, down: true);
        _pointer.Begin();

        Assert.False(Key(0x57, down: false));
        Assert.False(Mouse(MouseAction.Right, down: false));
        Assert.True(Key(0x57, down: true, "w"));
        Assert.True(Key(0x57, down: false));
        Assert.Equal("w", Assert.Single(_pointer.Take()).Text);
    }

    [Fact]
    public void CtrlAltEscAlwaysEndsIt()
    {
        OnPhone();
        Key(0xA2, down: true);
        Key(0xA4, down: true);
        Assert.True(_pointer.Key(0x1B, true, () => string.Empty, out var end));
        Assert.True(end);
        Assert.True(_pointer.End());
        Assert.False(_pointer.End());
        Assert.False(Key(0x41, down: true));
        Assert.Empty(_pointer.Take());
    }

    [Theory]
    [InlineData(0x0D, false, false, PhoneKey.Enter)]
    [InlineData(0x43, true, false, PhoneKey.Copy)]
    [InlineData(0x56, true, false, PhoneKey.Paste)]
    [InlineData(0x43, false, false, PhoneKey.Unspecified)]
    public void KeysThePhoneKnowsAreSentAsSuch(int key, bool ctrl, bool alt, PhoneKey expected)
    {
        OnPhone();

        if (ctrl)
        {
            Key(0xA2, down: true);
        }

        if (alt)
        {
            Key(0xA4, down: true);
        }

        Key((ushort)key, down: true, "c");
        var input = Assert.Single(_pointer.Take());
        Assert.Equal(expected, input.Key);
        Assert.Equal(expected == PhoneKey.Unspecified ? "c" : string.Empty, input.Text);
    }

    [Fact]
    public void ShortcutsOfThePcAreNotTypedButAltGrIs()
    {
        OnPhone();
        Key(0xA2, down: true);
        Key(0x53, down: true, "s");
        Assert.Empty(_pointer.Take());

        // Windows sends AltGr as left Ctrl and right Alt.
        Key(0xA5, down: true);
        Assert.True(_pointer.AltGr);
        Key(0x51, down: true, "@");
        Assert.Equal("@", Assert.Single(_pointer.Take()).Text);
        Key(0xA5, down: false);
        Key(0xA2, down: false);
        Key(0x1B, down: true);
        Assert.Equal(ScreenGlobalAction.Back, Assert.Single(_pointer.Take()).Global);
        Assert.False(Key(0x14, down: true));
    }

    [Fact]
    public void ANewStartBringsNothingOldAlong()
    {
        OnPhone();
        Move(1929, 500, 1919, 500);
        _pointer.End();
        OnPhone();
        Assert.Empty(_pointer.Take());
    }

    private bool Push(out EdgeCrossing? leaves) => _pointer.Mouse(MouseAction.Move, false, 2100, 540, 1919, 540, 0, _exits, _screens, TimeSpan.FromSeconds(1), out leaves);

    private void OnPhone()
    {
        Push(out _);
        Assert.True(_pointer.Begin());
    }

    private bool Move(int x, int y, int fromX, int fromY) => _pointer.Mouse(MouseAction.Move, false, x, y, fromX, fromY, 0, _exits, _screens, TimeSpan.FromSeconds(1), out _);

    private bool Mouse(MouseAction action, bool down = false, float notches = 0) => _pointer.Mouse(action, down, 1919, 500, 1919, 500, notches, _exits, _screens, TimeSpan.FromSeconds(1), out _);

    private bool Key(ushort key, bool down, string text = "") => _pointer.Key(key, down, () => text, out _);
}
