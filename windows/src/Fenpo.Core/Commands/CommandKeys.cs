namespace Fenpo.Core.Commands;

/// <summary>
/// A key combination as the user writes it, e.g. "Ctrl + Shift + M".
/// </summary>
/// <param name="Modifiers">Windows virtual-key codes held meanwhile.</param>
/// <param name="Key">The key.</param>
public sealed record KeyCombination(IReadOnlyList<ushort> Modifiers, ushort Key);

/// <summary>
/// Reads and writes key combinations. The names are the ones on the keys, so they are the same in both languages.
/// </summary>
public static class CommandKeys
{
    private static readonly Dictionary<string, ushort> _modifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = 0x11, ["Strg"] = 0x11, ["Control"] = 0x11, ["Alt"] = 0x12, ["Shift"] = 0x10, ["Win"] = 0x5B, ["Windows"] = 0x5B,
    };

    private static readonly Dictionary<string, ushort> _keys = Build();

    /// <summary>
    /// Reads a combination.
    /// </summary>
    /// <param name="text">What the user wrote.</param>
    /// <returns>The keys, or null when a name is unknown or there is no key after the held ones.</returns>
    public static KeyCombination? Read(string text)
    {
        // "Ctrl + +" is the plus key: a plus at the end belongs to the key.
        var clean = text.Trim();
        var plus = clean.EndsWith('+');
        var parts = (plus ? clean[..^1] : clean).Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

        if (plus)
        {
            parts.Add("Plus");
        }

        if (parts.Count is 0 or > 5)
        {
            return null;
        }

        var held = new List<ushort>();

        foreach (var part in parts[..^1])
        {
            if (!_modifiers.TryGetValue(part, out var modifier))
            {
                return null;
            }

            if (!held.Contains(modifier))
            {
                held.Add(modifier);
            }
        }

        if (_keys.TryGetValue(parts[^1], out var key))
        {
            return new KeyCombination(held, key);
        }

        // Windows alone opens the Start menu; the other held keys do nothing alone.
        return _modifiers.TryGetValue(parts[^1], out var alone) && alone == 0x5B ? new KeyCombination(held, alone) : null;
    }

    /// <summary>
    /// Writes a combination the user pressed.
    /// </summary>
    /// <param name="ctrl">Ctrl was held.</param>
    /// <param name="shift">Shift was held.</param>
    /// <param name="alt">Alt was held.</param>
    /// <param name="windows">The Windows key was held.</param>
    /// <param name="key">Windows virtual-key code of the last key.</param>
    /// <returns>For example "Ctrl + Shift + M", or null while only held keys are down or for a key nothing can press later.</returns>
    public static string? Write(bool ctrl, bool shift, bool alt, bool windows, ushort key)
    {
        if (_keys.FirstOrDefault(k => k.Value == key).Key is not { } name)
        {
            return null;
        }

        string?[] parts = [ctrl ? "Ctrl" : null, shift ? "Shift" : null, alt ? "Alt" : null, windows ? "Win" : null, name];
        return string.Join(" + ", parts.Where(p => p is not null));
    }

    private static Dictionary<string, ushort> Build()
    {
        var keys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Esc"] = 0x1B, ["Space"] = 0x20, ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D,
            ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["PgUp"] = 0x21, ["PgDn"] = 0x22,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrtSc"] = 0x2C, ["Plus"] = 0xBB, ["Minus"] = 0xBD, ["-"] = 0xBD, [","] = 0xBC, ["."] = 0xBE,
        };

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            keys[letter.ToString()] = letter;
        }

        for (var digit = '0'; digit <= '9'; digit++)
        {
            keys[digit.ToString()] = digit;
        }

        for (var number = 1; number <= 24; number++)
        {
            keys[$"F{number}"] = (ushort)(0x6F + number);
        }

        return keys;
    }
}
