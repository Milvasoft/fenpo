using Fenpo.Core.Activity;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Fenpo.Transport.Share;
using Microsoft.Extensions.Hosting;

namespace Fenpo.App.Services;

/// <summary>
/// Writes down what Fenpo does between the PC and the phones (<see cref="ActivityLog"/>), while that page is on.
/// </summary>
/// <param name="log">The list.</param>
/// <param name="settings">Settings.</param>
/// <param name="channel">Phones that come and go.</param>
/// <param name="transfers">Files.</param>
/// <param name="commands">Commands from the phone.</param>
/// <param name="mirror">The phone's screen.</param>
/// <param name="screen">The PC's screen.</param>
/// <param name="share">Sharing by QR code.</param>
/// <param name="sound">Sound.</param>
/// <param name="pointer">Mouse and keyboard.</param>
public sealed class ActivityService(
    ActivityLog log,
    ISettingsStore settings,
    PhoneChannel channel,
    FileTransferService transfers,
    PcCommandService commands,
    ScreenMirrorService mirror,
    PcScreenService screen,
    ShareServer share,
    SoundService sound,
    PhonePointerService pointer) : IHostedService
{
    private readonly ActivityLog _log = log;
    private readonly ISettingsStore _settings = settings;
    private readonly PhoneChannel _channel = channel;
    private readonly Lock _lock = new();
    private readonly HashSet<string> _written = [];
    private readonly Dictionary<string, string> _here = [];
    private bool _mirroring;
    private bool _looking;
    private bool _pointing;
    private SoundDirection _sound;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.Changed += (sender, e) => OnConnection();
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.LockPc)
            {
                Add(ActivityKind.PcLocked, phone: message.Device.Name);
            }
        };
        transfers.Changed += (sender, e) => OnTransfers();
        share.Downloaded += (sender, file) => Add(ActivityKind.SharedByLink, Path.GetFileName(file), 1, string.Empty);
        share.Received += (sender, file) => Add(ActivityKind.SharedByLink, Path.GetFileName(file), 1, string.Empty);
        commands.Ran += (sender, name) => Add(ActivityKind.CommandRun, name);
        mirror.Changed += (sender, e) => Once(ref _mirroring, mirror.State == ScreenState.Streaming, ActivityKind.PhoneScreenShown);
        screen.Changed += (sender, e) => Once(ref _looking, screen.Viewer is not null, ActivityKind.PcScreenShown, screen.Viewer);
        pointer.Changed += (sender, e) => Once(ref _pointing, pointer.Active, ActivityKind.MouseOnPhone);
        sound.Changed += (sender, e) =>
        {
            var now = sound.Running ? sound.Direction : SoundDirection.None;

            if (now != _sound && (_sound = now) != SoundDirection.None)
            {
                Add(now == SoundDirection.ToPhone ? ActivityKind.PcSoundPlayed : ActivityKind.PhoneSoundPlayed);
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Add(ActivityKind kind, string detail = "", int count = 0, string? phone = null)
    {
        if (_settings.Current.IsOn(AppPart.Activity))
        {
            _log.Add(kind, phone ?? _channel.Phone?.Name ?? string.Empty, detail, count);
        }
    }

    private void Once(ref bool was, bool now, ActivityKind kind, string? phone = null)
    {
        var began = now && !was;
        was = now;

        if (began)
        {
            Add(kind, phone: phone);
        }
    }

    private void OnConnection()
    {
        lock (_lock)
        {
            foreach (var (id, name) in _here.Where(h => !_channel.IsPresent(h.Key)).ToList())
            {
                _here.Remove(id);
                Add(ActivityKind.Disconnected, phone: name);
            }

            foreach (var phone in _channel.Phones.Where(p => _channel.IsPresent(p.Id) && !_here.ContainsKey(p.Id)))
            {
                _here[phone.Id] = phone.Status.Name;
                Add(ActivityKind.Connected, phone: phone.Status.Name);
            }
        }
    }

    private void OnTransfers()
    {
        foreach (var transfer in transfers.Transfers.Where(t => t.IsFinished && t.State is not (FileTransferState.Cancelled or FileTransferState.Declined)))
        {
            lock (_lock)
            {
                if (!_written.Add(transfer.Id))
                {
                    continue;
                }
            }

            var kind = transfer.State != FileTransferState.Completed ? ActivityKind.TransferFailed : transfer.Incoming ? ActivityKind.FilesReceived : ActivityKind.FilesSent;
            Add(kind, transfer.Files.Count > 0 ? transfer.Files[0].Name : string.Empty, transfer.Files.Count, _channel.NameOf(transfer.DeviceId) is { Length: > 0 } name ? name : null);
        }
    }
}
