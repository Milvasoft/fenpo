using WireNotification = Fenpo.Protocol.V1.PhoneNotification;

namespace Fenpo.Core.Notifications;

/// <summary>
/// Android keeps one notification for a conversation and updates it with every message, also with the user's own.
/// </summary>
public static class MirroredMessages
{
    /// <summary>
    /// Says whether an update brought a message from somebody else, so it pops up like a new notification.
    /// </summary>
    /// <param name="before">What the PC had under this key.</param>
    /// <param name="update">The update.</param>
    /// <returns>False for the user's own reply, for the same messages again and for what the phone itself showed silently.</returns>
    public static bool HasNew(WireNotification? before, WireNotification update)
    {
        if (update.Silent || update.PreExisting || update.Messages.LastOrDefault() is not { Sender.Length: > 0, SentAt: { } sent })
        {
            return false;
        }

        return before?.Messages.LastOrDefault()?.SentAt is not { } known || sent.ToDateTimeOffset() > known.ToDateTimeOffset();
    }
}
