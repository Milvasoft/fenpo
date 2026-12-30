using Fenpo.Protocol.V1;

namespace Fenpo.Core.Peers;

/// <summary>
/// The keys and buttons another PC holds down here, so that none stays down when it leaves.
/// </summary>
public sealed class HeldInput
{
    private readonly Dictionary<(uint Scan, bool Extended, uint Key), PeerKey> _keys = [];
    private readonly Dictionary<(PcButton Button, uint Extra), PeerButton> _buttons = [];

    /// <summary>
    /// Gets a value indicating whether a button is held.
    /// </summary>
    public bool Dragging => _buttons.Count > 0;

    /// <summary>
    /// Notes a key or a button.
    /// </summary>
    /// <param name="input">What was pressed or let go.</param>
    public void Note(PeerInput input)
    {
        if (input.ActionCase == PeerInput.ActionOneofCase.Key)
        {
            var key = input.Key;
            var id = (key.ScanCode, key.Extended, key.ScanCode == 0 ? key.VirtualKey : 0);

            if (key.Down)
            {
                _keys[id] = key;
            }
            else
            {
                _keys.Remove(id);
            }
        }
        else if (input.ActionCase == PeerInput.ActionOneofCase.Button)
        {
            var button = input.Button;
            var id = (button.Button, button.Extra);

            if (button.Down)
            {
                _buttons[id] = button;
            }
            else
            {
                _buttons.Remove(id);
            }
        }
    }

    /// <summary>
    /// Takes what lets go of everything.
    /// </summary>
    /// <returns>Keys, then buttons.</returns>
    public IReadOnlyList<PeerInput> LetGo()
    {
        PeerInput[] all =
        [
            .. _keys.Values.Select(k => new PeerInput { Key = new PeerKey { VirtualKey = k.VirtualKey, ScanCode = k.ScanCode, Extended = k.Extended } }),
            .. _buttons.Values.Select(b => new PeerInput { Button = new PeerButton { Button = b.Button, Extra = b.Extra } }),
        ];
        _keys.Clear();
        _buttons.Clear();
        return all;
    }
}
