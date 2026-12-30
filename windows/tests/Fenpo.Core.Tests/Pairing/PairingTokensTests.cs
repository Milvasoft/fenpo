using Fenpo.Core.Pairing;

namespace Fenpo.Core.Tests.Pairing;

public sealed class PairingTokensTests
{
    private readonly Clock _clock = new();
    private readonly PairingTokens _tokens;

    public PairingTokensTests() => _tokens = new PairingTokens(_clock);

    [Fact]
    public void AValidTokenPairsOnce()
    {
        var token = _tokens.Current;

        Assert.Equal(PairingTokenCheck.Valid, _tokens.Consume(token));
        Assert.Equal(PairingTokenCheck.Used, _tokens.Consume(token));
        Assert.NotEqual(token, _tokens.Current);
    }

    [Fact]
    public void ATokenRunsOut()
    {
        var token = _tokens.Current;
        _clock.Now += PairingTokens.Lifetime - TimeSpan.FromSeconds(1);
        Assert.Equal(token, _tokens.Current);

        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(PairingTokenCheck.Expired, _tokens.Consume(token));

        // The screen draws the next one; the old one is still known.
        Assert.NotEqual(token, _tokens.Current);
        Assert.Equal(PairingTokenCheck.Expired, _tokens.Consume(token));
    }

    [Fact]
    public void AClosedScreenEndsItsToken()
    {
        var token = _tokens.Current;
        _tokens.Invalidate();

        Assert.Equal(PairingTokenCheck.Expired, _tokens.Consume(token));
    }

    [Fact]
    public void AReplacedTokenNoLongerPairs()
    {
        var token = _tokens.Current;
        _tokens.Rotate();

        Assert.Equal(PairingTokenCheck.Expired, _tokens.Consume(token));
        Assert.Equal(PairingTokenCheck.Valid, _tokens.Consume(_tokens.Current));
    }

    [Fact]
    public void AnythingElseIsForeign()
    {
        Assert.Equal(PairingTokenCheck.Foreign, _tokens.Consume([]));
        Assert.Equal(PairingTokenCheck.Foreign, _tokens.Consume(new byte[16]));

        _tokens.Invalidate();
        Assert.Equal(PairingTokenCheck.Foreign, _tokens.Consume([]));
        Assert.Equal(PairingTokenCheck.Foreign, _tokens.Consume(new byte[3]));
    }

    [Fact]
    public void OnlyTheLastFewAreRemembered()
    {
        var token = _tokens.Current;
        Assert.Equal(PairingTokenCheck.Valid, _tokens.Consume(token));

        for (var i = 0; i < 20; i++)
        {
            _tokens.Rotate();
        }

        Assert.Equal(PairingTokenCheck.Foreign, _tokens.Consume(token));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
