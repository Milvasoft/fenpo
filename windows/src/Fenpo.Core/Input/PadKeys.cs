using Fenpo.Protocol.V1;

namespace Fenpo.Core.Input;

/// <summary>
/// The parts of the phone's controller that press a key of their own.
/// </summary>
public enum PadPart
{
    /// <summary>The lower of the four buttons.</summary>
    A,

    /// <summary>The right one.</summary>
    B,

    /// <summary>The left one.</summary>
    X,

    /// <summary>The upper one.</summary>
    Y,

    /// <summary>The left shoulder.</summary>
    LeftShoulder,

    /// <summary>The right shoulder.</summary>
    RightShoulder,

    /// <summary>The left trigger.</summary>
    LeftTrigger,

    /// <summary>The right trigger.</summary>
    RightTrigger,

    /// <summary>Back.</summary>
    Back,

    /// <summary>Start.</summary>
    Start,

    /// <summary>Pressing the left stick in.</summary>
    LeftStick,

    /// <summary>Pressing the right stick in.</summary>
    RightStick,

    /// <summary>The cross, up.</summary>
    Up,

    /// <summary>The cross, down.</summary>
    Down,

    /// <summary>The cross, to the left.</summary>
    Left,

    /// <summary>The cross, to the right.</summary>
    Right,

    /// <summary>The left stick, up.</summary>
    StickUp,

    /// <summary>The left stick, down.</summary>
    StickDown,

    /// <summary>The left stick, to the left.</summary>
    StickLeft,

    /// <summary>The left stick, to the right.</summary>
    StickRight,
}

/// <summary>
/// What a part of the controller presses.
/// </summary>
/// <param name="Part">The part.</param>
/// <param name="Key">Windows' number of a key, one of <see cref="PadKeys"/>' mouse buttons, or 0 for nothing.</param>
public sealed record PadKeyChoice(PadPart Part, int Key);

/// <summary>
/// The phone's controller as a keyboard and mouse, for games that know no controller and for a PC without its driver.
/// Turns states into keys going down and up. Not safe for several threads at once.
/// </summary>
public sealed class PadKeys
{
    /// <summary>The left mouse button.</summary>
    public const int MouseLeft = -1;

    /// <summary>The right mouse button.</summary>
    public const int MouseRight = -2;

    /// <summary>The middle mouse button.</summary>
    public const int MouseMiddle = -3;

    // How far a stick or a trigger goes before it counts as pressed, and before the pointer moves.
    private const float _pressed = 0.4f;
    private const float _still = 0.12f;

    // The pointer's pace with the stick all the way, in pixels a second.
    private const float _pace = 1500;

    private static readonly (PadPart Part, PadButton Button)[] _buttons =
    [
        (PadPart.A, PadButton.A), (PadPart.B, PadButton.B), (PadPart.X, PadButton.X), (PadPart.Y, PadButton.Y),
        (PadPart.LeftShoulder, PadButton.LeftShoulder), (PadPart.RightShoulder, PadButton.RightShoulder),
        (PadPart.Back, PadButton.Back), (PadPart.Start, PadButton.Start),
        (PadPart.LeftStick, PadButton.LeftStick), (PadPart.RightStick, PadButton.RightStick),
        (PadPart.Up, PadButton.Up), (PadPart.Down, PadButton.Down), (PadPart.Left, PadButton.Left), (PadPart.Right, PadButton.Right),
    ];

    private readonly Dictionary<PadPart, int> _keys;
    private HashSet<int> _down = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="PadKeys"/> class.
    /// </summary>
    /// <param name="choices">What the user chose; parts left out press Fenpo's own choice.</param>
    public PadKeys(IReadOnlyList<PadKeyChoice> choices)
    {
        _keys = Own.ToDictionary(c => c.Part, c => c.Key);

        foreach (var choice in choices.Where(c => Enum.IsDefined(c.Part) && c.Key is >= MouseMiddle and <= 254))
        {
            _keys[choice.Part] = choice.Key;
        }
    }

    /// <summary>
    /// Gets Fenpo's own choice: W, A, S and D to walk, the space bar to jump, the triggers as the mouse's buttons.
    /// </summary>
    public static IReadOnlyList<PadKeyChoice> Own { get; } =
    [
        new(PadPart.A, 0x20), new(PadPart.B, 'C'), new(PadPart.X, 'R'), new(PadPart.Y, 'E'),
        new(PadPart.LeftShoulder, 'Q'), new(PadPart.RightShoulder, 'F'), new(PadPart.LeftTrigger, MouseRight), new(PadPart.RightTrigger, MouseLeft),
        new(PadPart.Back, 0x09), new(PadPart.Start, 0x1B), new(PadPart.LeftStick, 0xA0), new(PadPart.RightStick, 'V'),
        new(PadPart.Up, 0x26), new(PadPart.Down, 0x28), new(PadPart.Left, 0x25), new(PadPart.Right, 0x27),
        new(PadPart.StickUp, 'W'), new(PadPart.StickDown, 'S'), new(PadPart.StickLeft, 'A'), new(PadPart.StickRight, 'D'),
    ];

    /// <summary>
    /// Takes the controller's new state.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The keys that change, those going up first. A key two parts press goes up with the last of them.</returns>
    public IReadOnlyList<(int Key, bool Down)> Take(PadState state)
    {
        var x = PadReport.Stick(state.LeftX);
        var y = PadReport.Stick(state.LeftY);
        var held = _buttons.Where(b => (state.Buttons & (uint)b.Button) != 0).Select(b => b.Part).ToList();
        AddWhen(held, PadPart.LeftTrigger, state.LeftTrigger > _pressed);
        AddWhen(held, PadPart.RightTrigger, state.RightTrigger > _pressed);
        AddWhen(held, PadPart.StickUp, y > _pressed);
        AddWhen(held, PadPart.StickDown, y < -_pressed);
        AddWhen(held, PadPart.StickLeft, x < -_pressed);
        AddWhen(held, PadPart.StickRight, x > _pressed);
        return Change([.. held.Select(p => _keys[p]).Where(k => k != 0)]);
    }

    /// <summary>
    /// Lets everything go.
    /// </summary>
    /// <returns>The keys that go up.</returns>
    public IReadOnlyList<(int Key, bool Down)> LetGo() => Change([]);

    /// <summary>
    /// How the pointer moves with the right stick: slowly near the middle, so that aiming works.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>Pixels a second, right and down.</returns>
    public static (float X, float Y) Pointer(PadState state)
    {
        var x = PadReport.Stick(state.RightX);
        var y = PadReport.Stick(state.RightY);
        var far = Math.Min(1, MathF.Sqrt((x * x) + (y * y)));

        if (far < _still)
        {
            return (0, 0);
        }

        var part = (far - _still) / (1 - _still);
        var pace = _pace * part * part / far;
        return (x * pace, -y * pace);
    }

    private static void AddWhen(List<PadPart> held, PadPart part, bool pressed)
    {
        if (pressed)
        {
            held.Add(part);
        }
    }

    private IReadOnlyList<(int Key, bool Down)> Change(HashSet<int> down)
    {
        var changes = _down.Except(down).Select(k => (k, false)).Concat(down.Except(_down).Select(k => (k, true))).ToList();
        _down = down;
        return changes;
    }
}
