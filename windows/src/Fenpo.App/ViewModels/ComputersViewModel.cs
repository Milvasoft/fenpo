using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Peers;
using Fenpo.Transport.Peers;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The Computers page: the user's other PCs, what each may do here, the row their screens stand in, and new ones.
/// </summary>
public sealed partial class ComputersViewModel : ObservableObject, IDisposable
{
    private readonly PeerService _peers;
    private readonly PeerInputService _input;
    private readonly PeerScreenService _screens;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// Initializes a new instance of the <see cref="ComputersViewModel"/> class.
    /// </summary>
    /// <param name="peers">The PCs.</param>
    /// <param name="input">Mouse and keyboard between them.</param>
    /// <param name="screens">Screens between them.</param>
    /// <param name="localization">Strings.</param>
    public ComputersViewModel(PeerService peers, PeerInputService input, PeerScreenService screens, LocalizationService localization)
    {
        _peers = peers;
        _input = input;
        _screens = screens;
        _localization = localization;
        _peers.Changed += OnChanged;
        _input.Changed += OnChanged;
        _screens.Changed += OnChanged;
        _peers.PairingAsked += OnPairingAsked;
        _peers.Open(true);
        Follow();
    }

    /// <summary>
    /// Raised when both PCs show digits to compare.
    /// </summary>
    public event EventHandler<PcPairing>? PairingBegan;

    /// <summary>Gets the paired PCs.</summary>
    public ObservableCollection<PeerRowViewModel> Pcs { get; } = [];

    /// <summary>Gets the PCs in the row, from left to right.</summary>
    public ObservableCollection<PeerPlace> Places { get; } = [];

    /// <summary>Gets the PCs found in the network.</summary>
    public ObservableCollection<NearbyPc> Nearby { get; } = [];

    /// <summary>Gets or sets this PC's name and where it is.</summary>
    [ObservableProperty]
    public partial string Mine { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether a PC is paired.</summary>
    [ObservableProperty]
    public partial bool HasPcs { get; set; }

    /// <summary>Gets or sets a value indicating whether none was found yet.</summary>
    [ObservableProperty]
    public partial bool LooksOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether more than this PC stands in the row.</summary>
    [ObservableProperty]
    public partial bool HasRow { get; set; }

    /// <summary>Gets or sets the address the user typed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand))]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>Gets or sets what came of the last pairing.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether a PC is being asked.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand))]
    public partial bool Asking { get; set; }

    /// <summary>
    /// Asks a PC to be paired.
    /// </summary>
    /// <param name="address">Where it is.</param>
    /// <returns>A task.</returns>
    public Task PairWithAsync(string address) => PairAsync(() => _peers.PairAsync(address.Trim()));

    /// <summary>
    /// Asks a PC found in the network to be paired.
    /// </summary>
    /// <param name="pc">The PC.</param>
    /// <returns>A task.</returns>
    public Task PairWithAsync(NearbyPc pc) => PairAsync(() => _peers.PairAsync(pc));

    private async Task PairAsync(Func<Task<(PcPairing? Pairing, PcPairingEnd End)>> ask)
    {
        if (Asking)
        {
            return;
        }

        Asking = true;
        Message = string.Empty;

        try
        {
            var (pairing, end) = await ask();

            if (pairing is null)
            {
                Say(end, string.Empty);
                return;
            }

            Begin(pairing);
        }
        finally
        {
            Asking = false;
        }
    }

    /// <summary>
    /// Forgets a PC.
    /// </summary>
    /// <param name="pc">PC.</param>
    /// <returns>A task.</returns>
    public Task ForgetAsync(PeerRowViewModel pc) => _peers.ForgetAsync(pc.DeviceId);

    /// <summary>
    /// Moves a PC one place in the row.
    /// </summary>
    /// <param name="place">PC.</param>
    /// <param name="left">To the left.</param>
    public void Move(PeerPlace place, bool left) => _peers.Move(place.DeviceId, left);

    /// <inheritdoc/>
    public void Dispose()
    {
        _peers.Changed -= OnChanged;
        _input.Changed -= OnChanged;
        _screens.Changed -= OnChanged;
        _peers.PairingAsked -= OnPairingAsked;
        _peers.Open(false);
    }

    private bool CanPair() => !Asking && PeerAddress.TryRead(Address.Trim(), out _, out _);

    [RelayCommand(CanExecute = nameof(CanPair))]
    private Task PairAsync() => PairWithAsync(Address);

    private void OnPairingAsked(object? sender, PcPairing pairing) => _dispatcher.Post(() => Begin(pairing));

    private void Begin(PcPairing pairing)
    {
        Message = string.Empty;
        _ = pairing.End.ContinueWith(end => _dispatcher.Post(() => Say(end.Result, pairing.Name)), TaskScheduler.Default);

        if (PairingBegan is null)
        {
            // Nobody can compare the digits any more.
            pairing.Decide(false);
            return;
        }

        PairingBegan.Invoke(this, pairing);
    }

    private void Say(PcPairingEnd end, string name)
    {
        Message = end switch
        {
            PcPairingEnd.Paired => _localization.Format("Peers_Paired", name),
            PcPairingEnd.Refused => _localization.GetString("Peers_Refused"),
            PcPairingEnd.NotReady => _localization.GetString("Peers_NotReady"),
            PcPairingEnd.Unreachable => _localization.GetString("Peers_Unreachable"),
            _ => _localization.GetString("Peers_Lost"),
        };

        if (end == PcPairingEnd.Paired)
        {
            Address = string.Empty;
        }
    }

    private void OnChanged(object? sender, EventArgs e) => _dispatcher.Post(Follow);

    private void Follow()
    {
        Mine = _peers.MyAddress is { } address ? _localization.Format("Peers_Mine", _peers.MyName, address) : _peers.MyName;
        var pcs = _peers.Pcs;

        foreach (var gone in Pcs.Where(row => pcs.All(p => p.DeviceId != row.DeviceId)).ToList())
        {
            Pcs.Remove(gone);
        }

        foreach (var pc in pcs)
        {
            var row = Pcs.FirstOrDefault(r => r.DeviceId == pc.DeviceId);

            if (row is null)
            {
                Pcs.Add(row = new PeerRowViewModel(pc.DeviceId, _peers, _localization));
            }

            row.Follow(pc, _input.With == pc.Name && pc.Name.Length > 0, _input.Guest == pc.Name && pc.Name.Length > 0, _screens.Viewer == pc.Name && pc.Name.Length > 0);
        }

        HasPcs = Pcs.Count > 0;
        var order = _peers.Row;
        HasRow = order.Count > 1;
        PeerPlace[] places = [.. order.Select((id, i) => new PeerPlace(id, id == _peers.Me ? _localization.GetString("Peers_This") : pcs.First(p => p.DeviceId == id).Name, id == _peers.Me, i > 0, i < order.Count - 1))];
        Fill(Places, places);
        Fill(Nearby, _peers.Nearby);
        LooksOnly = Nearby.Count == 0;
    }

    // Only when something changed, so that the keyboard's focus stays where it is.
    private static void Fill<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted)
    {
        if (list.SequenceEqual(wanted))
        {
            return;
        }

        list.Clear();

        foreach (var item in wanted)
        {
            list.Add(item);
        }
    }
}

/// <summary>
/// A PC's place in the row.
/// </summary>
/// <param name="DeviceId">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsThis">Whether it is this PC.</param>
/// <param name="CanLeft">Whether there is a place to its left.</param>
/// <param name="CanRight">Whether there is one to its right.</param>
public sealed record PeerPlace(string DeviceId, string Name, bool IsThis, bool CanLeft, bool CanRight);

/// <summary>
/// A paired PC on the Computers page.
/// </summary>
public sealed partial class PeerRowViewModel : ObservableObject
{
    private readonly PeerService _peers;
    private readonly LocalizationService _localization;

    // Set while the row follows what is saved, so that this is not taken for the user's hand.
    private bool _following;

    /// <summary>
    /// Initializes a new instance of the <see cref="PeerRowViewModel"/> class.
    /// </summary>
    /// <param name="deviceId">Its id.</param>
    /// <param name="peers">The PCs.</param>
    /// <param name="localization">Strings.</param>
    public PeerRowViewModel(string deviceId, PeerService peers, LocalizationService localization)
    {
        DeviceId = deviceId;
        _peers = peers;
        _localization = localization;
    }

    /// <summary>Gets its id.</summary>
    public string DeviceId { get; }

    /// <summary>Gets or sets its name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the line under it.</summary>
    [ObservableProperty]
    public partial string State { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it is connected.</summary>
    [ObservableProperty]
    public partial bool Connected { get; set; }

    /// <summary>Gets or sets a value indicating whether its screen can be seen here.</summary>
    [ObservableProperty]
    public partial bool CanWatch { get; set; }

    /// <summary>Gets or sets a value indicating whether this PC's mouse goes on to it.</summary>
    [ObservableProperty]
    public partial bool InRow { get; set; }

    /// <summary>Gets or sets a value indicating whether it may be controlled from there.</summary>
    [ObservableProperty]
    public partial bool MayControl { get; set; }

    /// <summary>Gets or sets a value indicating whether it may show this PC's screen.</summary>
    [ObservableProperty]
    public partial bool MayWatch { get; set; }

    /// <summary>Gets or sets a value indicating whether the clipboard is shared.</summary>
    [ObservableProperty]
    public partial bool SharesClipboard { get; set; }

    /// <summary>
    /// Shows a PC as it is.
    /// </summary>
    /// <param name="pc">The PC.</param>
    /// <param name="hasMouse">Whether this PC's mouse is there.</param>
    /// <param name="isGuest">Whether its mouse is here.</param>
    /// <param name="watches">Whether it looks at this PC's screen.</param>
    public void Follow(PairedPc pc, bool hasMouse, bool isGuest, bool watches)
    {
        _following = true;
        Name = pc.Name;
        Connected = _peers.IsConnected(DeviceId);
        CanWatch = Connected && _peers.LetsWatch(DeviceId);
        InRow = _peers.Row.Contains(DeviceId);
        MayControl = pc.MayControl;
        MayWatch = pc.MayWatch;
        SharesClipboard = pc.SharesClipboard;
        State = _localization.GetString(
            !Connected ? "Peers_Away"
            : hasMouse ? "Peers_MouseIsThere"
            : watches ? "Peers_Watches"
            : isGuest ? "Peers_MouseIsHere"
            : !CanWatch ? "Peers_NoScreen"
            : "Peers_Connected");
        _following = false;
    }

    partial void OnInRowChanged(bool value)
    {
        if (!_following)
        {
            _peers.Put(DeviceId, value);
        }
    }

    partial void OnMayControlChanged(bool value) => Allow(p => p with { MayControl = value });

    partial void OnMayWatchChanged(bool value) => Allow(p => p with { MayWatch = value });

    partial void OnSharesClipboardChanged(bool value) => Allow(p => p with { SharesClipboard = value });

    private void Allow(Func<PairedPc, PairedPc> change)
    {
        if (!_following)
        {
            _peers.Allow(DeviceId, change);
        }
    }
}
