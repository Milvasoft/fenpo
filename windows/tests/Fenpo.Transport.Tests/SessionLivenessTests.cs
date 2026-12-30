using Fenpo.Protocol.V1;

namespace Fenpo.Transport.Tests;

public sealed class SessionLivenessTests
{
    private readonly TestClock _clock = new();

    [Fact]
    public void AQuietSessionIsPingedAndTwoMissesEndIt()
    {
        var session = new SessionLiveness(_clock);

        Assert.Equal(SessionCheck.None, After(session, 14));
        Assert.Equal(SessionCheck.Ping, After(session, 1));
        Assert.Equal(SessionCheck.None, After(session, 9));
        Assert.Equal(SessionCheck.None, After(session, 1));
        Assert.Equal(SessionCheck.Ping, After(session, 5));
        Assert.Equal(SessionCheck.None, After(session, 9));

        // 40 seconds after the last message, inside the 45 the phone may at most be shown as connected.
        Assert.Equal(SessionCheck.Dead, After(session, 1));
    }

    [Fact]
    public void AnyMessageCountsAsLife()
    {
        var session = new SessionLiveness(_clock);
        After(session, 15);
        After(session, 10);

        session.Heard(ownMessage: true);

        Assert.Equal(SessionCheck.None, After(session, 14));
        Assert.Equal(SessionCheck.Ping, After(session, 1));
        Assert.Equal(SessionCheck.None, After(session, 10));
    }

    [Fact]
    public void AnOlderSessionHasFourSecondsAfterANewOne()
    {
        var silent = new SessionLiveness(_clock);
        var answering = new SessionLiveness(_clock);
        silent.Ask(quick: true);
        answering.Ask(quick: true);

        Assert.Equal(SessionCheck.None, After(silent, 3));
        answering.Heard(ownMessage: false);

        // Another new session does not start the silent one's time over.
        silent.Ask(quick: true);
        Assert.Equal(SessionCheck.Dead, After(silent, 1));
        Assert.Equal(SessionCheck.None, answering.Check());
    }

    [Fact]
    public void AfterSleepASessionGetsTheNormalTime()
    {
        var session = new SessionLiveness(_clock);
        _clock.Advance(TimeSpan.FromHours(8));
        session.Ask(quick: false);

        Assert.Equal(SessionCheck.None, After(session, 9));
        Assert.Equal(SessionCheck.None, After(session, 1));
        Assert.Equal(SessionCheck.Ping, After(session, 5));
        Assert.Equal(SessionCheck.Dead, After(session, 10));
    }

    [Fact]
    public void AMovingTransferKeepsTheSessionButDoesNotProveIt()
    {
        var session = new SessionLiveness(_clock);
        After(session, 15);

        for (var i = 0; i < 10; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(5));
            session.DataMoved();
            Assert.Equal(SessionCheck.None, After(session, 5));
            Assert.True(session.IsDoubtful);
            Assert.Equal(SessionCheck.Ping, After(session, 5));
        }
    }

    [Fact]
    public void APingOnItsWayIsNotADoubtYet()
    {
        var session = new SessionLiveness(_clock);
        After(session, 15);

        Assert.False(session.IsDoubtful);
        _clock.Advance(SessionLiveness.DoubtAfter);
        Assert.True(session.IsDoubtful);

        session.Heard(ownMessage: false);
        Assert.False(session.IsDoubtful);
    }

    [Fact]
    public void NextCheckFollowsWhatIsDue()
    {
        var session = new SessionLiveness(_clock);
        Assert.Equal(SessionLiveness.PingInterval, session.NextCheck());

        After(session, 15);
        Assert.Equal(SessionLiveness.DoubtAfter, session.NextCheck());

        _clock.Advance(SessionLiveness.DoubtAfter);
        Assert.Equal(SessionLiveness.AnswerTime - SessionLiveness.DoubtAfter, session.NextCheck());

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(TimeSpan.Zero, session.NextCheck());
    }

    [Fact]
    public void TheAppComesBeforeItsExtensions()
    {
        var app = new SessionLiveness(_clock, SessionRole.App);
        var share = new SessionLiveness(_clock, SessionRole.Share);
        share.Heard(ownMessage: true);

        Assert.Same(app, Best(share, app));

        // Until the app stops answering: then an extension is better than nothing.
        app.Ask(quick: false);
        _clock.Advance(SessionLiveness.DoubtAfter);
        Assert.Same(share, Best(share, app));
    }

    [Fact]
    public void WithoutRolesTheSessionThePhoneUsedLastIsBest()
    {
        var older = new SessionLiveness(_clock);
        var newer = new SessionLiveness(_clock);
        Assert.Same(newer, Best(older, newer));

        // A pong proves life, but the phone did not choose that session.
        older.Heard(ownMessage: false);
        Assert.Same(newer, Best(older, newer));

        older.Heard(ownMessage: true);
        Assert.Same(older, Best(older, newer));
    }

    private static SessionLiveness Best(params SessionLiveness[] sessions) => SessionLiveness.BestFirst(sessions, s => s)[0];

    private SessionCheck After(SessionLiveness session, int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        return session.Check();
    }
}
