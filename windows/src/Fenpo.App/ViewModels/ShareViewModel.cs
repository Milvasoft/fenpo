using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Transport;
using Fenpo.Transport.Share;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A file in the sharing window.
/// </summary>
/// <param name="Path">Its path on this PC.</param>
/// <param name="Name">Its name.</param>
/// <param name="Glyph">An arrow for the way it goes.</param>
/// <param name="State">Size, or that it was downloaded or arrived.</param>
public sealed record SharedFileRow(string Path, string Name, string Glyph, string State);

/// <summary>
/// Shares files with a device that has no Fenpo, for as long as the window is open.
/// </summary>
public sealed partial class ShareViewModel : ObservableObject
{
    private const string _outGlyph = "\uE898";
    private const string _inGlyph = "\uE896";

    private readonly ShareServer _server;
    private readonly LanWatcher _network;
    private readonly FileTransferService _transfers;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly List<string> _files = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ShareViewModel"/> class.
    /// </summary>
    /// <param name="server">The page for the other device.</param>
    /// <param name="network">The PC's addresses.</param>
    /// <param name="transfers">Where incoming files go.</param>
    /// <param name="localization">Texts.</param>
    public ShareViewModel(ShareServer server, LanWatcher network, FileTransferService transfers, LocalizationService localization)
    {
        _server = server;
        _network = network;
        _transfers = transfers;
        _localization = localization;
    }

    /// <summary>
    /// Gets what is shared and what came.
    /// </summary>
    public ObservableCollection<SharedFileRow> Items { get; } = [];

    /// <summary>Gets or sets the QR code.</summary>
    [ObservableProperty]
    public partial ImageSource? Code { get; set; }

    /// <summary>Gets or sets the address in the code, to type by hand.</summary>
    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the page can be reached.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffline))]
    public partial bool IsSharing { get; set; }

    /// <summary>Gets a value indicating whether there is no network to share on.</summary>
    public bool IsOffline => !IsSharing;

    /// <summary>Gets or sets a value indicating whether the other device may send files too.</summary>
    [ObservableProperty]
    public partial bool Receives { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the other device opened the page.</summary>
    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    /// <summary>
    /// Starts to share.
    /// </summary>
    /// <param name="files">What to offer; may be empty, then the other device can only send.</param>
    /// <returns>A task that completes when the code is drawn.</returns>
    public async Task StartAsync(IEnumerable<string> files)
    {
        Status = _localization.GetString("Share_Waiting");
        _server.Downloaded += OnDownloaded;
        _server.Received += OnReceived;
        _server.Opened += OnOpened;
        _server.Receives = Receives;

        // The first address that is not in a VPN: the other device is in the same room.
        var vpn = ControlServer.VpnAddresses().Select(v => v.Address).ToHashSet();

        if (_network.Addresses.FirstOrDefault(a => !vpn.Contains(a)) is { } address && _server.Start(address, _transfers.IncomingFolder, Texts()))
        {
            IsSharing = true;
            Address = _server.Address!.ToString();
            Add(files);
            Code = await QrCode.DrawAsync(Address);
        }
    }

    /// <summary>
    /// Ends sharing.
    /// </summary>
    /// <returns>A task that completes when nobody can reach the files any more.</returns>
    public async Task StopAsync()
    {
        _server.Downloaded -= OnDownloaded;
        _server.Received -= OnReceived;
        _server.Opened -= OnOpened;
        IsSharing = false;
        await _server.StopAsync();
    }

    /// <summary>
    /// Offers more files.
    /// </summary>
    /// <param name="files">Paths.</param>
    public void Add(IEnumerable<string> files)
    {
        foreach (var file in files.Where(f => File.Exists(f) && !_files.Contains(f, StringComparer.OrdinalIgnoreCase)))
        {
            _files.Add(file);
            Items.Add(new SharedFileRow(file, Path.GetFileName(file), _outGlyph, FilesViewModel.Size((ulong)new FileInfo(file).Length, _localization)));
        }

        _server.Files = _files;
    }

    partial void OnReceivesChanged(bool value) => _server.Receives = value;

    [RelayCommand]
    private void CopyAddress()
    {
        var data = new DataPackage();
        data.SetText(Address);
        Clipboard.SetContent(data);
        Status = _localization.GetString("Share_Copied");
    }

    private void OnOpened(object? sender, EventArgs e) => _dispatcher.Post(() => Status = _localization.GetString("Share_Opened"));

    private void OnDownloaded(object? sender, string file) => _dispatcher.Post(() =>
    {
        if (Items.FirstOrDefault(i => i.Path == file && i.Glyph == _outGlyph) is { } row)
        {
            Items[Items.IndexOf(row)] = row with { State = _localization.GetString("Share_Downloaded") };
        }
    });

    private void OnReceived(object? sender, string file) => _dispatcher.Post(() => Items.Add(new SharedFileRow(file, Path.GetFileName(file), _inGlyph, _localization.GetString("Share_Arrived"))));

    private ShareTexts Texts() => new(
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
        _localization.Format("SharePage_Title", Environment.MachineName),
        _localization.GetString("SharePage_Lead"),
        _localization.GetString("SharePage_Empty"),
        _localization.GetString("SharePage_Download"),
        _localization.GetString("SharePage_SendTitle"),
        _localization.GetString("SharePage_Send"),
        _localization.GetString("SharePage_Sending"),
        _localization.GetString("SharePage_Sent"),
        _localization.GetString("SharePage_Failed"),
        _localization.GetString("SharePage_Full"));
}
