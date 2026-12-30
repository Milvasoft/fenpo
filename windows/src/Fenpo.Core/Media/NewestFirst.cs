using Fenpo.Protocol.V1;

namespace Fenpo.Core.Media;

/// <summary>
/// Joins the pictures of the two ways of a screen. After a change from one to the other some of the old way are still
/// coming; what is older than the last one shown is left out. Safe for both ways' threads.
/// </summary>
/// <param name="show">Gets what is to be shown.</param>
public sealed class NewestFirst(Action<StreamPacket> show)
{
    private readonly Action<StreamPacket> _show = show;
    private readonly Lock _lock = new();
    private ulong _last;

    /// <summary>
    /// Takes a packet of either way.
    /// </summary>
    /// <param name="packet">Packet.</param>
    public void Take(StreamPacket packet)
    {
        lock (_lock)
        {
            if (packet.Track == StreamTrack.Video)
            {
                // Parameter sets have the time of the key frame behind them.
                if (_last > 0 && (packet.PtsUs < _last || (packet.PtsUs == _last && !packet.KeyFrame)))
                {
                    return;
                }

                _last = packet.PtsUs;
            }

            _show(packet);
        }
    }
}
