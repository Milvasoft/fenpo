using Fenpo.Core.Channel;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Tests.Channel;

/// <summary>
/// What a session keeps so that a new connection loses and repeats nothing.
/// </summary>
public sealed class SessionMemoryTests
{
    private readonly MovingClock _clock = new();
    private readonly SessionMemory _memory;

    public SessionMemoryTests() => _memory = new SessionMemory("s-1", _clock);

    [Fact]
    public void OnlyWhatThePhoneLacksIsSentAgainInOrder()
    {
        Say("one");
        Say("two");
        Say("three");

        Assert.Equal(["two", "three"], Lacking(2));
        Assert.Equal([], Lacking(4));
    }

    [Fact]
    public void AConfirmationInAPingForgetsWhatArrived()
    {
        Say("one");
        Say("two");

        Assert.True(_memory.Accept(new Envelope { Id = 1, Ping = new Ping { Received = 3 } }));

        Assert.Equal([], Lacking(0));
    }

    [Fact]
    public void AMessageThatCameAlreadyIsNotTakenAgain()
    {
        Assert.True(_memory.Accept(Message("a", 5)));
        Assert.False(_memory.Accept(Message("a", 5)));
        Assert.False(_memory.Accept(Message("b", 4)));
        Assert.True(_memory.Accept(Message("c", 6)));
        Assert.Equal(6ul, _memory.Received);
    }

    [Fact]
    public void TheHelloOfANewConnectionIsNotCounted()
    {
        _memory.Accept(Message("a", 5));

        Assert.True(_memory.Accept(new Envelope { Id = 1, Hello = new Hello() }));
        Assert.Equal(5ul, _memory.Received);
    }

    [Fact]
    public void WhatIsOldIsNoLongerWorthSending()
    {
        Say("old");
        _clock.Move(TimeSpan.FromSeconds(16));
        Say("new");

        Assert.Equal(["new"], Lacking(0));
    }

    [Fact]
    public void AClickIsNotRepeatedButLettingGoIs()
    {
        _memory.Take(new Envelope { PhoneInput = new PhoneInput { Button = new PhoneButton { Button = PcButton.Left, Down = true } } });
        _memory.Take(new Envelope { PhoneInput = new PhoneInput { Move = new PcPointerMove { Dx = 4 } } });
        _memory.Take(new Envelope { PhoneInput = new PhoneInput { Button = new PhoneButton { Button = PcButton.Left, Down = false } } });
        _memory.Take(new Envelope { Ping = new Ping() });

        var left = Assert.Single(_memory.Missing(0)!);
        Assert.False(Envelope.Parser.ParseFrom(left).PhoneInput.Button.Down);
    }

    [Fact]
    public void ASessionThatForgotSomethingThePhoneLacksCannotGoOn()
    {
        for (var i = 0; i < SessionMemory.MaxMessages + 1; i++)
        {
            Say($"{i}");
        }

        Assert.Null(_memory.Missing(1));
        Assert.Equal(SessionMemory.MaxMessages, _memory.Missing(2)!.Count);
    }

    [Fact]
    public void APhoneThatClaimsMoreThanWasSentStartsOver() => Assert.Null(_memory.Missing(9));

    [Fact]
    public void PingsCarryWhatWasReceived()
    {
        _memory.Accept(Message("a", 7));
        var ping = new Envelope { Ping = new Ping() };
        _memory.Take(ping);

        Assert.Equal(7ul, ping.Ping.Received);
        Assert.Equal(2ul, ping.Id);
    }

    private static Envelope Message(string text, ulong id = 0) => new() { Id = id, WifiWanted = new WifiWanted { Reason = text } };

    private void Say(string text) => _memory.Take(Message(text));

    private IEnumerable<string> Lacking(ulong received) => _memory.Missing(received)!.Select(b => Envelope.Parser.ParseFrom(b).WifiWanted.Reason);

    private sealed class MovingClock : TimeProvider
    {
        private long _ticks = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Move(TimeSpan by) => _ticks += by.Ticks;
    }
}
