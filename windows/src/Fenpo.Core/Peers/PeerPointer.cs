using Fenpo.Core.Input;
using Fenpo.Protocol.V1;

namespace Fenpo.Core.Peers;

/// <summary>
/// Decides which events of this PC's mouse and keyboard go to another PC (protocol/README.md, Two PCs). What went down
/// here also comes up here, and Ctrl+Alt+Esc always brings the mouse home.
/// </summary>
public sealed class PeerPointer
{
    private const ushort _escape = 0x1B;

    private readonly HashSet<uint> _keysAway = [];
    private readonly HashSet<uint> _buttonsAway = [];
    private readonly HashSet<uint> _buttonsHome = [];
    private readonly List<PeerInput> _waiting = [];
    private float _dx;
    private float _dy;
    private float _scrollX;
    private float _scrollY;
    private bool _ctrl;
    private bool _alt;

    /// <summary>
    /// Gets a value indicating whether the mouse and keyboard are another PC's now.
    /// </summary>
    public bool Away { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a button is held on this PC; a drag stays here.
    /// </summary>
    public bool Dragging => _buttonsHome.Count > 0;

    /// <summary>
    /// The mouse goes away. Nothing held before goes with it.
    /// </summary>
    public void Leave()
    {
        Clear();
        Away = true;
    }

    /// <summary>
    /// The mouse goes on from one PC to the next: what was meant for the last one is dropped.
    /// </summary>
    public void Change() => Clear();

    /// <summary>
    /// The mouse is this PC's again.
    /// </summary>
    /// <returns>False when it already was.</returns>
    public bool Return()
    {
        if (!Away)
        {
            return false;
        }

        Away = false;
        Clear();
        _keysAway.Clear();
        _buttonsHome.Clear();
        return true;
    }

    /// <summary>
    /// Adds a move.
    /// </summary>
    /// <param name="dx">Right, in pixels.</param>
    /// <param name="dy">Down.</param>
    /// <returns>True when this PC must not get it.</returns>
    public bool Move(float dx, float dy)
    {
        if (Away)
        {
            _dx += dx;
            _dy += dy;
        }

        return Away;
    }

    /// <summary>
    /// Adds a turn of the wheel.
    /// </summary>
    /// <param name="right">Notches to the right.</param>
    /// <param name="down">Notches towards the user.</param>
    /// <returns>True when this PC must not get it.</returns>
    public bool Wheel(float right, float down)
    {
        if (Away)
        {
            _scrollX += right;
            _scrollY += down;
        }

        return Away;
    }

    /// <summary>
    /// Adds a button.
    /// </summary>
    /// <param name="button">Button; unspecified for one at the side.</param>
    /// <param name="extra">1 or 2 for a button at the side.</param>
    /// <param name="down">Pressed.</param>
    /// <returns>True when this PC must not get it.</returns>
    public bool Button(PcButton button, uint extra, bool down)
    {
        var id = ((uint)button * 4) + extra;

        if (!Away || (!down && _buttonsHome.Contains(id)))
        {
            _ = down ? _buttonsHome.Add(id) : _buttonsHome.Remove(id);
            return false;
        }

        // One that went down on the PC before this one comes up nowhere.
        if (down ? _buttonsAway.Add(id) : _buttonsAway.Remove(id))
        {
            Settle();
            _waiting.Add(new PeerInput { Button = new PeerButton { Button = button, Extra = extra, Down = down } });
        }

        return true;
    }

    /// <summary>
    /// Adds a key.
    /// </summary>
    /// <param name="key">Windows virtual-key code.</param>
    /// <param name="scan">Its place on the keyboard.</param>
    /// <param name="extended">Whether that is one of the later added places.</param>
    /// <param name="down">Pressed, also when it repeats.</param>
    /// <param name="end">True when the user wants the mouse back.</param>
    /// <returns>True when this PC must not get it.</returns>
    public bool Key(ushort key, uint scan, bool extended, bool down, out bool end)
    {
        end = false;

        // The Ctrl that Windows adds to AltGr; the other PC's keyboard layout adds its own.
        if (scan > 0xFF)
        {
            return Away;
        }

        switch (key)
        {
            case 0x11 or 0xA2 or 0xA3:
                _ctrl = down;
                break;
            case 0x12 or 0xA4 or 0xA5:
                _alt = down;
                break;
        }

        if (!Away)
        {
            return false;
        }

        var id = key | (extended ? 0x10000u : 0);

        if (!down && !_keysAway.Remove(id))
        {
            // Pressed while the keyboard was still this PC's: Windows has to see it come up.
            return false;
        }

        if (down)
        {
            _keysAway.Add(id);

            if (key == _escape && _ctrl && _alt)
            {
                end = true;
                return true;
            }
        }

        Settle();
        _waiting.Add(new PeerInput { Key = new PeerKey { VirtualKey = key, ScanCode = scan, Extended = extended, Down = down } });
        return true;
    }

    /// <summary>
    /// Takes what is to be sent now. Moves and turns of the wheel are summed up between two calls.
    /// </summary>
    /// <returns>Messages in order.</returns>
    public IReadOnlyList<PeerInput> Take()
    {
        Settle();
        PeerInput[] all = [.. _waiting];
        _waiting.Clear();
        return all;
    }

    private void Clear()
    {
        _waiting.Clear();
        _buttonsAway.Clear();
        _dx = _dy = _scrollX = _scrollY = 0;
    }

    // What was summed so far comes before a button or a key.
    private void Settle()
    {
        if (_dx != 0 || _dy != 0)
        {
            _waiting.Add(new PeerInput { Move = new PcPointerMove { Dx = _dx, Dy = _dy } });
            _dx = _dy = 0;
        }

        if (_scrollX != 0 || _scrollY != 0)
        {
            _waiting.Add(new PeerInput { Scroll = new PcScroll { Dx = _scrollX, Dy = _scrollY } });
            _scrollX = _scrollY = 0;
        }
    }
}
