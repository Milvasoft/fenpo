using Fenpo.Protocol.V1;

namespace Fenpo.Core.Input;

/// <summary>
/// Something the mouse did.
/// </summary>
public enum MouseAction
{
    /// <summary>It moved.</summary>
    Move,

    /// <summary>The left button.</summary>
    Left,

    /// <summary>The right button.</summary>
    Right,

    /// <summary>The wheel's button.</summary>
    Middle,

    /// <summary>The wheel turned.</summary>
    Wheel,

    /// <summary>The wheel was pushed sideways.</summary>
    SideWheel,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>
/// Whose the mouse and keyboard are.
/// </summary>
public enum PointerPlace
{
    /// <summary>The PC's.</summary>
    OnPc,

    /// <summary>The phone was asked and has not answered yet; they are still the PC's.</summary>
    Asked,

    /// <summary>The phone's.</summary>
    OnPhone,
}

/// <summary>
/// Decides which mouse and keyboard events go to the phone (protocol/README.md, The PC's mouse and keyboard on the phone).
/// It never keeps what belongs to the PC: a key or button that went down here also comes up here, and Ctrl+Alt+Esc
/// always ends it.
/// </summary>
public sealed class PhonePointer
{
    private const ushort _escape = 0x1B;

    private readonly ScreenEdge _edge = new();
    private readonly HashSet<ushort> _keysDown = [];
    private readonly HashSet<MouseAction> _buttonsDown = [];
    private readonly HashSet<MouseAction> _pcButtons = [];
    private readonly List<PhoneInput> _waiting = [];
    private float _dx;
    private float _dy;
    private float _scrollX;
    private float _scrollY;
    private bool _ctrl;
    private bool _alt;
    private bool _shift;
    private bool _altGr;

    /// <summary>
    /// Gets whose they are now.
    /// </summary>
    public PointerPlace Place { get; private set; }

    /// <summary>
    /// Gets a value indicating whether Shift is held.
    /// </summary>
    public bool Shift => _shift;

    /// <summary>
    /// Gets a value indicating whether AltGr is held.
    /// </summary>
    public bool AltGr => _altGr;

    /// <summary>
    /// Adds a mouse event.
    /// </summary>
    /// <param name="action">What.</param>
    /// <param name="down">For a button: pressed.</param>
    /// <param name="x">Where the pointer would be.</param>
    /// <param name="y">Height.</param>
    /// <param name="fromX">Where it is.</param>
    /// <param name="fromY">Height.</param>
    /// <param name="notches">For the wheel, away from the user or to the right.</param>
    /// <param name="exits">Where phones lie at the PC's screens.</param>
    /// <param name="screens">The PC's screens.</param>
    /// <param name="now">Time from any fixed start.</param>
    /// <param name="leaves">Where it leaves the PC now; the phone there has to be asked.</param>
    /// <returns>True when the PC must not get the event.</returns>
    public bool Mouse(MouseAction action, bool down, int x, int y, int fromX, int fromY, float notches, IReadOnlyList<ScreenExit> exits, IReadOnlyList<ScreenArea> screens, TimeSpan now, out EdgeCrossing? leaves)
    {
        leaves = null;

        if (Place != PointerPlace.OnPhone)
        {
            if (action is MouseAction.Left or MouseAction.Right or MouseAction.Middle)
            {
                _ = down ? _pcButtons.Add(action) : _pcButtons.Remove(action);
            }
            else if (action == MouseAction.Move && Place == PointerPlace.OnPc && _edge.Move(exits, screens, fromX, fromY, x, y, _pcButtons.Count > 0, now) is { } crossing)
            {
                Place = PointerPlace.Asked;
                leaves = crossing;
            }

            return false;
        }

        switch (action)
        {
            case MouseAction.Move:
                _dx += x - fromX;
                _dy += y - fromY;
                break;
            case MouseAction.Wheel:
                _scrollY -= notches;
                break;
            case MouseAction.SideWheel:
                _scrollX += notches;
                break;
            case MouseAction.Left or MouseAction.Right or MouseAction.Middle:
                if (!down && _pcButtons.Remove(action))
                {
                    return false;
                }

                _ = down ? _buttonsDown.Add(action) : _buttonsDown.Remove(action);
                Settle();
                _waiting.Add(new PhoneInput { Button = new PhoneButton { Button = action == MouseAction.Left ? PcButton.Left : action == MouseAction.Right ? PcButton.Right : PcButton.Middle, Down = down } });
                break;
        }

        return true;
    }

    /// <summary>
    /// Adds a keyboard event.
    /// </summary>
    /// <param name="key">Windows virtual-key code.</param>
    /// <param name="down">Pressed, also when it repeats.</param>
    /// <param name="text">What the key writes on this keyboard, asked only when needed.</param>
    /// <param name="end">True when the user wants the mouse back.</param>
    /// <returns>True when the PC must not get the event.</returns>
    public bool Key(ushort key, bool down, Func<string> text, out bool end)
    {
        end = false;

        switch (key)
        {
            case 0x10 or 0xA0 or 0xA1:
                _shift = down;
                break;
            case 0x11 or 0xA2 or 0xA3:
                _ctrl = down;
                break;
            case 0x12 or 0xA4:
                _alt = down;
                break;
            case 0xA5:
                _alt = down;
                _altGr = down;
                break;
        }

        if (Place != PointerPlace.OnPhone)
        {
            return false;
        }

        if (!down)
        {
            // Pressed while the keyboard was still the PC's: Windows has to see it come up.
            return _keysDown.Remove(key);
        }

        if (key == _escape && _ctrl && _alt)
        {
            end = true;
            _keysDown.Add(key);
            return true;
        }

        // The lamp belongs to the PC's keyboard and decides what the keys write.
        if (key is 0x14 or 0x90)
        {
            return false;
        }

        _keysDown.Add(key);

        if (Of(key, text) is { } input)
        {
            Settle();
            _waiting.Add(input);
        }

        return true;
    }

    /// <summary>
    /// The user sends them to a phone without the edge; the phone has to be asked.
    /// </summary>
    /// <returns>False when they are not the PC's now.</returns>
    public bool Ask()
    {
        if (Place != PointerPlace.OnPc)
        {
            return false;
        }

        Place = PointerPlace.Asked;
        return true;
    }

    /// <summary>
    /// The phone answered.
    /// </summary>
    /// <returns>False when nobody waits for that any more.</returns>
    public bool Begin()
    {
        if (Place != PointerPlace.Asked)
        {
            return false;
        }

        Clear();
        Place = PointerPlace.OnPhone;
        return true;
    }

    /// <summary>
    /// The mouse and keyboard are the PC's again.
    /// </summary>
    /// <returns>False when they already were.</returns>
    public bool End()
    {
        if (Place == PointerPlace.OnPc)
        {
            return false;
        }

        Place = PointerPlace.OnPc;
        Clear();
        _keysDown.Clear();
        _pcButtons.Clear();
        return true;
    }

    /// <summary>
    /// Takes what is to be sent now. Moves and turns of the wheel are summed up between two calls.
    /// </summary>
    /// <returns>Messages in order.</returns>
    public IReadOnlyList<PhoneInput> Take()
    {
        Settle();
        PhoneInput[] all = [.. _waiting];
        _waiting.Clear();
        return all;
    }

    private void Clear()
    {
        _waiting.Clear();
        _buttonsDown.Clear();
        _dx = _dy = _scrollX = _scrollY = 0;
    }

    // What was summed so far comes before a button or a key.
    private void Settle()
    {
        if (_dx != 0 || _dy != 0)
        {
            _waiting.Add(new PhoneInput { Move = new PcPointerMove { Dx = _dx, Dy = _dy } });
            _dx = _dy = 0;
        }

        if (_scrollX != 0 || _scrollY != 0)
        {
            _waiting.Add(new PhoneInput { Scroll = new PcScroll { Dx = _scrollX, Dy = _scrollY } });
            _scrollX = _scrollY = 0;
        }
    }

    private PhoneInput? Of(ushort key, Func<string> text)
    {
        var phoneKey = key switch
        {
            0x0D => PhoneKey.Enter,
            0x08 => PhoneKey.Backspace,
            0x2E => PhoneKey.Delete,
            0x25 => PhoneKey.Left,
            0x27 => PhoneKey.Right,
            0x24 => PhoneKey.Home,
            0x23 => PhoneKey.End,
            0x41 when _ctrl && !_alt => PhoneKey.SelectAll,
            0x43 when _ctrl && !_alt => PhoneKey.Copy,
            0x58 when _ctrl && !_alt => PhoneKey.Cut,
            0x56 when _ctrl && !_alt => PhoneKey.Paste,
            _ => PhoneKey.Unspecified,
        };

        if (phoneKey != PhoneKey.Unspecified)
        {
            return new PhoneInput { Key = phoneKey };
        }

        if (key == _escape)
        {
            return new PhoneInput { Global = ScreenGlobalAction.Back };
        }

        if (key is 0x5B or 0x5C)
        {
            return new PhoneInput { Global = ScreenGlobalAction.Home };
        }

        // Ctrl or Alt alone with a letter is a shortcut of the PC, not text; both together are AltGr.
        if (_ctrl != _alt)
        {
            return null;
        }

        var written = new string([.. text().Where(c => !char.IsControl(c))]);
        return written.Length > 0 ? new PhoneInput { Text = written } : null;
    }
}
