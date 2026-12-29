using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Channel;

/// <summary>
/// Builds the PC's status for a phone; the same on every channel, since each one replaces the last.
/// </summary>
public static class PcStatusMessage
{
    /// <summary>
    /// Builds the message.
    /// </summary>
    /// <param name="phones">Phone status.</param>
    /// <param name="wake">Adapters that can wake the PC.</param>
    /// <returns>The status.</returns>
    public static PcStatus Create(IPhoneStatusSource phones, IWakeTargets wake)
    {
        // What the PC gets over Bluetooth is the iPhone's (ANCS, MAP); Fenpo on the iPhone is who asks.
        var iphone = phones.StatusOf(PhoneKind.Iphone);
        var status = new PcStatus { NotificationsSubscribed = iphone.NotificationsAvailable, MessagesAvailable = iphone.MessagesAvailable };
        status.WakeTargets.AddRange(wake.Current);
        return status;
    }
}
