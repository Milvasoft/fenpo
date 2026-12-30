using Fenpo.Core.Commands;

namespace Fenpo.Core.Tests.Commands;

public sealed class CommandKeysTests
{
    [Theory]
    [InlineData("Ctrl + Shift + M", new ushort[] { 0x11, 0x10 }, 0x4D)]
    [InlineData("ctrl+c", new ushort[] { 0x11 }, 0x43)]
    [InlineData("F5", new ushort[0], 0x74)]
    [InlineData("Win", new ushort[0], 0x5B)]
    [InlineData("Win + D", new ushort[] { 0x5B }, 0x44)]
    [InlineData("Ctrl + +", new ushort[] { 0x11 }, 0xBB)]
    [InlineData("Alt+F4", new ushort[] { 0x12 }, 0x73)]
    public void ACombinationIsRead(string text, ushort[] held, int key)
    {
        var keys = CommandKeys.Read(text);
        Assert.NotNull(keys);
        Assert.Equal(held, keys.Modifiers);
        Assert.Equal(key, keys.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl + Shift")]
    [InlineData("Ctrl + Foo")]
    [InlineData("M + Ctrl")]
    [InlineData("F25")]
    public void AnythingElseIsNot(string text) => Assert.Null(CommandKeys.Read(text));

    [Fact]
    public void KeysAndTextNeedTheirContent()
    {
        Assert.Null(PcCommands.Create(null, "A", PcCommands.Keys, "Ctrl", false, false));
        Assert.Null(PcCommands.Create(null, "A", PcCommands.Text, "", false, false));
        var text = PcCommands.Create(null, "A", PcCommands.Text, "Hello ", false, false, "star", 3)!;
        Assert.Equal(("Hello ", "star", 3u), (text.Arguments, text.Icon, text.Color));
        Assert.Equal(("", 0u), (PcCommands.Create(null, "A", "x", "", false, false, "nothing", 9)!.Icon, PcCommands.Create(null, "A", "x", "", false, false, "nothing", 9)!.Color));

        var shown = Assert.Single(PcCommands.ListFor([text]).Commands);
        Assert.Equal(("star", 3u), (shown.Icon, shown.Color));
        Assert.DoesNotContain("Hello", shown.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, false, false, 0x4D, "Ctrl + Shift + M")]
    [InlineData(false, false, false, true, 0x44, "Win + D")]
    [InlineData(false, false, false, false, 0x2E, "Delete")]
    [InlineData(false, false, true, false, 0x73, "Alt + F4")]
    public void WhatIsPressedIsWrittenSoThatItReadsBack(bool ctrl, bool shift, bool alt, bool windows, int key, string expected)
    {
        var text = CommandKeys.Write(ctrl, shift, alt, windows, (ushort)key);
        Assert.Equal(expected, text);
        Assert.Equal((ushort)key, CommandKeys.Read(text!)!.Key);
    }

    [Theory]
    [InlineData(0x11)]
    [InlineData(0x5B)]
    [InlineData(0xFF)]
    public void AHeldKeyAloneIsNotWritten(int key) => Assert.Null(CommandKeys.Write(true, false, false, false, (ushort)key));
}
