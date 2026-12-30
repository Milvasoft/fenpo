using Fenpo.Core.Input;
using Fenpo.Core.Peers;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fenpo.Core.Tests.Peers;

public sealed class PeerTests
{
    private static readonly ScreenArea[] _screens = [new(0, 0, 1920, 1080), new(1920, 200, 3840, 1280)];
    private static readonly TimeSpan _now = TimeSpan.FromSeconds(1);

    [Fact]
    public void BothPcsComputeTheSameSixDigits()
    {
        var (a, b) = (new byte[32], Enumerable.Repeat((byte)1, 32).ToArray());
        var (nonceA, nonceB) = (Enumerable.Repeat((byte)2, 32).ToArray(), Enumerable.Repeat((byte)3, 32).ToArray());

        var code = PcPairingCode.Of(a, b, nonceA, nonceB);

        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(code, PcPairingCode.Of(a, b, nonceA, nonceB));
        Assert.NotEqual(code, PcPairingCode.Of(b, a, nonceA, nonceB));
        Assert.NotEqual(code, PcPairingCode.Of(a, b, nonceB, nonceA));
    }

    [Fact]
    public void ARandomNumberChosenLaterIsNoticed()
    {
        var nonce = Enumerable.Repeat((byte)7, 32).ToArray();
        var commitment = PcPairingCode.Commit(nonce);

        Assert.True(PcPairingCode.Matches(nonce, commitment));
        Assert.False(PcPairingCode.Matches(new byte[32], commitment));
        Assert.False(PcPairingCode.Matches(nonce.AsSpan(0, 16), PcPairingCode.Commit(nonce.AsSpan(0, 16))));
        Assert.False(PcPairingCode.Matches(nonce, []));
    }

    [Fact]
    public void ThePcsStayInTheirFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fenpo-pcs-{Guid.NewGuid():N}.json");

        try
        {
            var pcs = new PairedPcs(path, NullLogger<PairedPcs>.Instance);
            var changes = 0;
            pcs.Changed += (_, _) => changes++;
            pcs.Save(new PairedPc("b", "Laptop", new string('a', 64)));
            pcs.Update("b", p => p with { MayWatch = true, Addresses = ["10.0.0.2:5000"] });
            pcs.Update("gone", p => p with { MayWatch = true });

            var again = Assert.Single(new PairedPcs(path, NullLogger<PairedPcs>.Instance).All);
            Assert.Equal(2, changes);
            Assert.True(again is { MayWatch: true, MayControl: true, SharesClipboard: true, Name: "Laptop" });
            Assert.Equal(["10.0.0.2:5000"], again.Addresses);
            pcs.Remove("b");
            Assert.Empty(new PairedPcs(path, NullLogger<PairedPcs>.Instance).All);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void TheScreenIsNotShownUnlessTheUserAllowsIt() => Assert.False(new PairedPc("b", "Laptop", string.Empty).MayWatch);

    [Fact]
    public void TheRowLeadsFromOnePcToTheNext()
    {
        var row = PcRow.Of(["a", "me", "b", "c", "b"], "me");

        Assert.Equal(["a", "me", "b", "c"], row);
        Assert.Equal("a", PcRow.Next(row, "me", PhoneSide.Left, _ => true));
        Assert.Equal("b", PcRow.Next(row, "me", PhoneSide.Right, _ => true));
        Assert.Equal("c", PcRow.Next(row, "me", PhoneSide.Right, id => id != "b"));
        Assert.Equal("me", PcRow.Next(row, "a", PhoneSide.Right, _ => true));
        Assert.Null(PcRow.Next(row, "a", PhoneSide.Left, _ => true));
        Assert.Null(PcRow.Next(row, "x", PhoneSide.Left, _ => true));
    }

    [Fact]
    public void ThePcsCanBeArranged()
    {
        IReadOnlyList<string> row = ["me", "b"];

        Assert.Equal(["b", "me"], PcRow.Move(row, "b", left: true));
        Assert.Same(row, PcRow.Move(row, "me", left: true));
        Assert.Equal(["me"], PcRow.Put(row, "b", inside: false));
        Assert.Equal(["me", "b", "c"], PcRow.Put(row, "c", inside: true));
        Assert.Equal(["me"], PcRow.Of([], "me"));
    }

    [Fact]
    public void ThePointerCrossesFromScreenToScreenAndStaysOnThem()
    {
        var cursor = new PeerCursor(_screens, PhoneSide.Left, 0.5, more: false);

        Assert.Equal((4, 539), cursor.At);
        Assert.Null(cursor.Move(1950, 0, false, _now));
        Assert.Equal((1954, 539), cursor.At);
        Assert.Null(cursor.Move(0, -5000, false, _now));
        Assert.Equal((1954, 200), cursor.At);
        Assert.Null(cursor.Move(9000, 0, false, _now));
        Assert.Equal((3839, 200), cursor.At);
    }

    [Fact]
    public void ItLeavesWhereItCameInAndAtTheFarSideOnlyWhenAPcStandsThere()
    {
        var home = new PeerCursor(_screens, PhoneSide.Left, 0.25, more: false);
        var on = new PeerCursor(_screens, PhoneSide.Left, 0.25, more: true);

        var left = home.Move(-200, 0, false, _now);
        Assert.Equal(PhoneSide.Left, left?.Side);
        Assert.Equal(0.25, left!.Value.Height, 0.002);
        Assert.Null(home.Move(-200, 0, buttonDown: true, _now));
        Assert.Null(on.Move(3000, 0, false, _now));
        Assert.Equal(PhoneSide.Right, on.Move(1000, 300, false, _now)?.Side);
    }

    [Fact]
    public void FromAWindowItNeverLeaves()
    {
        var cursor = new PeerCursor(_screens, PhoneSide.None, 0, more: false);

        Assert.Null(cursor.Move(-9000, 0, false, _now));
        Assert.Null(cursor.Move(float.NaN, 0, false, _now));
        Assert.Equal(0, cursor.At.X);
    }

    [Fact]
    public void NothingGoesOutWhileTheMouseIsAtHome()
    {
        var pointer = new PeerPointer();

        Assert.False(pointer.Move(5, 5));
        Assert.False(pointer.Wheel(0, 1));
        Assert.False(pointer.Button(PcButton.Left, 0, down: true));
        Assert.True(pointer.Dragging);
        Assert.False(pointer.Key(0x41, 30, false, true, out _));
        Assert.Empty(pointer.Take());
        Assert.False(pointer.Return());
    }

    [Fact]
    public void AwayEverythingGoesOutInOrder()
    {
        var pointer = new PeerPointer();
        pointer.Leave();

        Assert.True(pointer.Move(3, 4));
        Assert.True(pointer.Move(1, 1));
        Assert.True(pointer.Button(PcButton.Unspecified, 2, down: true));
        Assert.True(pointer.Key(0x25, 75, true, true, out _));
        Assert.True(pointer.Wheel(0, 0.5f));

        var sent = pointer.Take();
        Assert.Equal([PeerInput.ActionOneofCase.Move, PeerInput.ActionOneofCase.Button, PeerInput.ActionOneofCase.Key, PeerInput.ActionOneofCase.Scroll], sent.Select(i => i.ActionCase));
        Assert.Equal((4f, 5f), (sent[0].Move.Dx, sent[0].Move.Dy));
        Assert.Equal(2u, sent[1].Button.Extra);
        Assert.True(sent[2].Key is { Extended: true, ScanCode: 75, Down: true });
    }

    [Fact]
    public void WhatWentDownHereComesUpHere()
    {
        var pointer = new PeerPointer();
        pointer.Button(PcButton.Left, 0, down: true);
        pointer.Key(0x10, 42, false, true, out _);
        pointer.Leave();

        Assert.False(pointer.Button(PcButton.Left, 0, down: false));
        Assert.False(pointer.Key(0x10, 42, false, false, out _));
        Assert.Empty(pointer.Take());
    }

    [Fact]
    public void AltGrIsOneKey()
    {
        // Windows shows it as a left Ctrl of its own (scan 0x21D) and the right Alt.
        var pointer = new PeerPointer();
        pointer.Leave();

        Assert.True(pointer.Key(0xA2, 0x21D, false, true, out _));
        Assert.True(pointer.Key(0xA5, 0x38, true, true, out _));
        Assert.True(pointer.Key(0x1B, 1, false, true, out var end));

        Assert.False(end);
        Assert.Equal([0xA5u, 0x1Bu], pointer.Take().Select(i => i.Key.VirtualKey));
    }

    [Fact]
    public void CtrlAltEscBringsTheMouseHome()
    {
        var pointer = new PeerPointer();
        pointer.Leave();
        pointer.Key(0xA2, 29, false, true, out _);
        pointer.Key(0xA4, 56, false, true, out var early);

        Assert.True(pointer.Key(0x1B, 1, false, true, out var end));
        Assert.False(early);
        Assert.True(end);
        Assert.True(pointer.Return());
        Assert.False(pointer.Move(1, 1));
        Assert.Empty(pointer.Take());
    }

    [Fact]
    public void NothingStaysDownWhenTheOtherPcLeaves()
    {
        var held = new HeldInput();
        held.Note(new PeerInput { Key = new PeerKey { VirtualKey = 0x11, ScanCode = 29, Down = true } });
        held.Note(new PeerInput { Key = new PeerKey { VirtualKey = 0x41, ScanCode = 30, Down = true } });
        held.Note(new PeerInput { Key = new PeerKey { VirtualKey = 0x41, ScanCode = 30 } });
        held.Note(new PeerInput { Button = new PeerButton { Button = PcButton.Right, Down = true } });
        Assert.True(held.Dragging);

        var let = held.LetGo();

        Assert.Equal(2, let.Count);
        Assert.True(let[0].Key is { ScanCode: 29, Down: false });
        Assert.True(let[1].Button is { Button: PcButton.Right, Down: false });
        Assert.Empty(held.LetGo());
        Assert.False(held.Dragging);
    }

    /// <summary>
    /// A virtual adapter of the other PC does not come before the address in this PC's own network.
    /// </summary>
    [Fact]
    public void TheAddressInTheSameNetworkComesFirst()
        => Assert.Equal(
            ["192.168.1.14:50000", "172.17.112.1:50000", "10.0.0.4:50000"],
            PeerAddress.BestFirst(["172.17.112.1:50000", "192.168.1.14:50000", "10.0.0.4:50000"], [System.Net.IPAddress.Parse("192.168.1.20")]));
}
