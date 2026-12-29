using Fenpo.Core.Notifications;
using Google.Protobuf.WellKnownTypes;
using WireMessage = Fenpo.Protocol.V1.NotificationMessage;
using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.Core.Tests.Notifications;

public sealed class MirroredMessagesTests
{
    [Fact]
    public void TheNextMessageIsNew() => Assert.True(MirroredMessages.HasNew(With(("Selin", 1)), With(("Selin", 1), ("Selin", 2))));

    [Fact]
    public void TheSameMessagesAgainAreNot() => Assert.False(MirroredMessages.HasNew(With(("Selin", 1)), With(("Selin", 1))));

    [Fact]
    public void TheUsersOwnReplyIsNot() => Assert.False(MirroredMessages.HasNew(With(("Selin", 1)), With(("Selin", 1), (string.Empty, 2))));

    [Fact]
    public void AMessageTakenBackIsNot() => Assert.False(MirroredMessages.HasNew(With(("Selin", 1), ("Selin", 2)), With(("Selin", 1))));

    [Fact]
    public void WhatThePhoneShowsSilentlyIsNot()
    {
        var update = With(("Selin", 1), ("Selin", 2));
        update.Silent = true;

        Assert.False(MirroredMessages.HasNew(With(("Selin", 1)), update));
    }

    [Fact]
    public void AnUpdateWithoutMessagesIsNot() => Assert.False(MirroredMessages.HasNew(With(), With()));

    private static WireNotification With(params (string Sender, int Second)[] messages)
    {
        var notification = new WireNotification { Key = "k" };
        notification.Messages.AddRange(messages.Select(m => new WireMessage { Sender = m.Sender, Text = "x", SentAt = new Timestamp { Seconds = m.Second } }));
        return notification;
    }
}
