using Fenpo.Protocol.V1;

namespace Fenpo.Core.Input;

/// <summary>
/// The state of the phone's controller, the way an Xbox 360 controller reports it: sticks from -32768 to 32767 with up and
/// right positive, triggers from 0 to 255.
/// </summary>
/// <param name="Buttons">XInput's button bits.</param>
/// <param name="LeftTrigger">The left trigger.</param>
/// <param name="RightTrigger">The right trigger.</param>
/// <param name="LeftX">The left stick, to the right.</param>
/// <param name="LeftY">The left stick, up.</param>
/// <param name="RightX">The right stick, to the right.</param>
/// <param name="RightY">The right stick, up.</param>
public readonly record struct PadReport(ushort Buttons, byte LeftTrigger, byte RightTrigger, short LeftX, short LeftY, short RightX, short RightY)
{
    // The phone's bit and XInput's.
    private static readonly (PadButton Phone, ushort Xbox)[] _bits =
    [
        (PadButton.Up, 0x0001), (PadButton.Down, 0x0002), (PadButton.Left, 0x0004), (PadButton.Right, 0x0008),
        (PadButton.Start, 0x0010), (PadButton.Back, 0x0020), (PadButton.LeftStick, 0x0040), (PadButton.RightStick, 0x0080),
        (PadButton.LeftShoulder, 0x0100), (PadButton.RightShoulder, 0x0200), (PadButton.Guide, 0x0400),
        (PadButton.A, 0x1000), (PadButton.B, 0x2000), (PadButton.X, 0x4000), (PadButton.Y, 0x8000),
    ];

    /// <summary>
    /// Reads what the phone sent. Every value is kept in its range, whatever came.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The report.</returns>
    public static PadReport From(PadState state)
    {
        var buttons = (ushort)_bits.Where(b => (state.Buttons & (uint)b.Phone) != 0).Aggregate(0, (all, b) => all | b.Xbox);
        return new PadReport(buttons, Trigger(state.LeftTrigger), Trigger(state.RightTrigger), Axis(state.LeftX), Axis(state.LeftY), Axis(state.RightX), Axis(state.RightY));
    }

    /// <summary>
    /// Tells whether anything is held: then a phone that says nothing any more has to be let go.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns><see langword="true"/> when a button, a trigger or a stick is.</returns>
    public static bool IsHeld(PadState state) => From(state) != default;

    /// <summary>
    /// Keeps a value between -1 and 1; what is no number is the middle.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The value in range.</returns>
    public static float Stick(float value) => float.IsNaN(value) ? 0 : Math.Clamp(value, -1, 1);

    private static short Axis(float value) => (short)Math.Round(Stick(value) * 32767);

    private static byte Trigger(float value) => (byte)Math.Round(Math.Max(0, Stick(value)) * 255);
}
