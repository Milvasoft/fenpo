using Fenpo.Core.Notifications;

namespace Fenpo.Core.Tests.Notifications;

public sealed class HeldNotificationsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OnlyWhatCameWhileThePhoneWasAwayIsSent()
    {
        var left = _now.AddMinutes(-30);
        (uint, DateTimeOffset)[] listed = [(1, _now.AddHours(-1)), (2, _now.AddMinutes(-20)), (3, _now.AddMinutes(-40))];

        Assert.Equal([1u, 3u], HeldNotifications.NotSent(listed, new HashSet<uint> { 1 }, HeldNotifications.Since(left, _now)).Order());
    }

    [Fact]
    public void WhatThePhoneKnewIsNotSentAgain()
    {
        (uint, DateTimeOffset)[] listed = [(7, _now.AddMinutes(-5))];

        Assert.Equal([7u], HeldNotifications.NotSent(listed, new HashSet<uint> { 7 }, _now.AddMinutes(-10)));
    }

    [Fact]
    public void AfterALongTimeOnlyTheNewestOfTheLastHoursAreSent()
    {
        Assert.Equal(_now.AddHours(-12), HeldNotifications.Since(_now.AddDays(-3), _now));

        var listed = Enumerable.Range(1, 30).Select(i => ((uint)i, _now.AddMinutes(-i))).ToList();
        var leftOut = HeldNotifications.NotSent(listed, new HashSet<uint>(), _now.AddHours(-12));

        Assert.Equal(Enumerable.Range(HeldNotifications.Most + 1, 30 - HeldNotifications.Most).Select(i => (uint)i), leftOut.Order());
    }
}
