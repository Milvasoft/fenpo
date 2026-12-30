using System.Runtime.InteropServices;
using Fenpo.Core.Calls;
using Fenpo.Core.Devices;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.ApplicationModel.Calls;
using Windows.Devices.Enumeration;
using Windows.Foundation.Metadata;
using Windows.Media.Devices;

// Windows 11 only: nothing here asks for the phone's line before IsOffered said so.
#pragma warning disable CA1416

namespace Fenpo.App.Services;

/// <summary>
/// The phone's calls on the PC (DECISIONS #80): Fenpo takes the part of a car kit, so the phone sends a call's sound over
/// Bluetooth and Windows plays it. Works with every phone, with or without Fenpo on it. The phone is asked again and again
/// while it is away, and its line is let go while the PC has no microphone, because an iPhone moves its call by itself.
/// </summary>
public sealed class CallSoundService(ISettingsStore settings, IPhoneStatusSource status, ILogger<CallSoundService> logger) : IHostedService
{
    // PKEY_Device_EnumeratorName: BTHENUM or BTHHFENUM for a sound device on Bluetooth.
    private const string _bus = "{a45c254e-df1c-4efd-8020-67d146a850e0} 24";
    private static readonly TimeSpan _look = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _answerWithin = TimeSpan.FromSeconds(20);

    private readonly ISettingsStore _settings = settings;
    private readonly IPhoneStatusSource _status = status;
    private readonly ILogger<CallSoundService> _logger = logger;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly Dictionary<Guid, PhoneLine> _lines = [];
    private readonly CancellationTokenSource _stopping = new();
    private CancellationTokenSource _wake = new();
    private PhoneLineTransportDevice? _device;
    private PhoneLineWatcher? _watcher;
    private PhoneCall? _call;
    private bool _keepOnPhone;
    private int _withoutLine;
    private int _failures;
    private DateTimeOffset _askAgain;

    /// <summary>
    /// Raised when the state or the call changed.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether this Windows and this copy of Fenpo can do it. The Store's copy does not ask for the
    /// phone line (Build-Release.ps1).
    /// </summary>
    public static bool IsOffered { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && ApiInformation.IsTypePresent("Windows.ApplicationModel.Calls.PhoneCall") && AsksForTheLine();

    /// <summary>
    /// Gets whether calls can come here.
    /// </summary>
    public CallSoundState State { get; private set; }

    /// <summary>
    /// Gets the call the phone has now, or <see langword="null"/>.
    /// </summary>
    public OngoingCall? Call { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the PC can start a call by itself.
    /// </summary>
    public bool CanDial => State == CallSoundState.Ready && Line() is { CanDial: true };

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _settings.Changed += (sender, current) =>
        {
            if ((current.CallsOnPc && current.IsOn(AppPart.Calls)) != (State != CallSoundState.Off))
            {
                LookNow();
            }
        };
        _ = Task.Run(() => RunAsync(_stopping.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        LetGo();
    }

    /// <summary>
    /// Asks the phone at once instead of after the pause.
    /// </summary>
    public void LookNow()
    {
        _failures = 0;
        _askAgain = default;
        _wake.Cancel();
    }

    /// <summary>
    /// Answers on the PC.
    /// </summary>
    /// <returns><see langword="true"/> when the phone took it.</returns>
    public async Task<bool> AnswerAsync()
    {
        _keepOnPhone = false;
        return await DoAsync("answer", async call => await call.AcceptIncomingAsync() == PhoneCallOperationStatus.Succeeded);
    }

    /// <summary>
    /// Declines a ringing call or hangs up.
    /// </summary>
    /// <returns><see langword="true"/> when the phone took it.</returns>
    public Task<bool> EndAsync() => DoAsync("end", async call => await (Call?.Stage == CallStage.Ringing ? call.RejectIncomingAsync() : call.EndAsync()) == PhoneCallOperationStatus.Succeeded);

    /// <summary>
    /// Turns the PC's microphone off or on for the call.
    /// </summary>
    /// <param name="muted">Off.</param>
    /// <returns><see langword="true"/> when it worked.</returns>
    public Task<bool> MuteAsync(bool muted) => DoAsync("mute", async call => await (muted ? call.MuteAsync() : call.UnmuteAsync()) == PhoneCallOperationStatus.Succeeded);

    /// <summary>
    /// Moves the call's sound.
    /// </summary>
    /// <param name="here">To the PC; <see langword="false"/> to the phone.</param>
    /// <returns><see langword="true"/> when it worked.</returns>
    public Task<bool> MoveAsync(bool here)
    {
        _keepOnPhone = !here;
        return DoAsync("move", call => PlaceAsync(call, here));
    }

    /// <summary>
    /// Presses a key of the phone's keypad during a call.
    /// </summary>
    /// <param name="key">0 to 9, * or #.</param>
    /// <returns><see langword="true"/> when it was sent.</returns>
    public Task<bool> PressAsync(char key)
    {
        DtmfKey? tone = key switch { >= '0' and <= '9' => (DtmfKey)(key - '0'), '*' => DtmfKey.Star, '#' => DtmfKey.Pound, _ => null };
        return tone is not { } known ? Task.FromResult(false) : DoAsync("key", async call => await call.SendDtmfKeyAsync(known, DtmfToneAudioPlayback.Play) == PhoneCallOperationStatus.Succeeded);
    }

    /// <summary>
    /// Calls a number at once, with the sound on the PC.
    /// </summary>
    /// <param name="number">The number.</param>
    /// <param name="name">The name to show.</param>
    /// <returns><see langword="true"/> when the phone calls.</returns>
    public async Task<bool> DialAsync(string number, string name)
    {
        if (!CanDial || Line() is not { } line)
        {
            return false;
        }

        try
        {
            _keepOnPhone = false;
            var result = await line.DialWithResultAsync(number, name);
            _logger.LogInformation("Calling from the PC: {Result}", result.DialCallStatus);
            LookNow();
            return result.DialCallStatus == PhoneCallOperationStatus.Succeeded;
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning("Calling from the PC failed: 0x{Result:X8}", exception.HResult);
            return false;
        }
    }

    // The package's own declaration: without it Windows refuses the line, so the page says so instead of trying.
    private static bool AsksForTheLine()
    {
        try
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppxManifest.xml")).Contains("phoneLineTransportManagement", StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<bool> PlaceAsync(PhoneCall call, bool here)
    {
        var place = here ? PhoneCallAudioDevice.LocalDevice : PhoneCallAudioDevice.RemoteDevice;
        return await call.ChangeAudioDeviceAsync(place) == PhoneCallOperationStatus.Succeeded;
    }

    private static CallStage? StageOf(PhoneCallStatus status) => status switch
    {
        PhoneCallStatus.Incoming => CallStage.Ringing,
        PhoneCallStatus.Dialing => CallStage.Dialing,
        PhoneCallStatus.Talking => CallStage.Talking,
        PhoneCallStatus.Held => CallStage.Held,
        _ => null,
    };

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _busy.WaitAsync(cancellationToken);

                try
                {
                    await LookAsync(cancellationToken);
                }
                finally
                {
                    _busy.Release();
                }
            }
            catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FileNotFoundException)
            {
                _logger.LogWarning("Looking for the phone's calls failed: 0x{Result:X8} {Reason}", exception.HResult, exception.Message);
                _askAgain = DateTimeOffset.Now + CallSound.Pause(_failures++);
                LetGo();
                Say(CallSoundState.Waiting);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            using var wake = new CancellationTokenSource();
            _wake = wake;

            // During a call each second, so that what the phone does shows even when Windows does not tell.
            await Task.Delay(State == CallSoundState.Ready ? TimeSpan.FromSeconds(1) : _look, CancellationTokenSource.CreateLinkedTokenSource(wake.Token, cancellationToken).Token).ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            _wake = new CancellationTokenSource();
        }
    }

    private async Task LookAsync(CancellationToken cancellationToken)
    {
        if (!_settings.Current.CallsOnPc || !_settings.Current.IsOn(AppPart.Calls))
        {
            LetGo();
            Say(CallSoundState.Off);
            return;
        }

        if (!IsOffered)
        {
            Say(CallSoundState.NotOffered);
            return;
        }

        // A call that is on stays where it is: the microphone's cable may come loose for a moment.
        if (Call is null && !CallSound.CanTalk(await MicrophonesAsync()))
        {
            LetGo();
            Say(CallSoundState.NoMicrophone);
            return;
        }

        if (_device is not null)
        {
            await FollowAsync();
            return;
        }

        if (DateTimeOffset.Now < _askAgain)
        {
            return;
        }

        var offered = (await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth))).ToList();
        var chosen = CallSound.Choose([.. offered.Select(d => d.Name)], _status.Current.Name);

        if (chosen < 0)
        {
            Say(CallSoundState.NoPhone);
            return;
        }

        await TakeAsync(offered[chosen], cancellationToken);
    }

    private async Task TakeAsync(DeviceInformation phone, CancellationToken cancellationToken)
    {
        var device = PhoneLineTransportDevice.FromId(phone.Id);

        if (await device.RequestAccessAsync() != DeviceAccessStatus.Allowed)
        {
            _askAgain = DateTimeOffset.Now + CallSound.Pause(_failures++);
            Say(CallSoundState.TakenElsewhere);
            return;
        }

        if (!device.IsRegistered())
        {
            device.RegisterApp();
        }

        if (!device.IsRegistered())
        {
            _logger.LogInformation("Windows did not give Fenpo the calls of {Phone}", phone.Name);
            _askAgain = DateTimeOffset.Now + CallSound.Pause(_failures++);
            Say(CallSoundState.TakenElsewhere);
            return;
        }

        var connected = false;

        try
        {
            connected = await device.ConnectAsync().AsTask(cancellationToken).WaitAsync(_answerWithin, cancellationToken);
        }
        catch (TimeoutException)
        {
            // As a no.
        }

        if (!connected)
        {
            device.UnregisterApp();
            _logger.LogInformation("{Phone} did not open its calls to the PC (attempt {Attempt})", phone.Name, _failures + 1);
            _askAgain = DateTimeOffset.Now + CallSound.Pause(_failures++);
            Say(CallSoundState.Waiting);
            return;
        }

        _failures = 0;
        _withoutLine = 0;
        _device = device;
        _logger.LogInformation("The calls of {Phone} come to the PC", phone.Name);
        var store = await PhoneCallManager.RequestStoreAsync();
        _watcher = store.RequestLineWatcher();
        _watcher.LineAdded += OnLine;
        _watcher.LineUpdated += OnLine;
        _watcher.LineRemoved += (sender, args) => Forget(args.LineId);
        _watcher.Start();
        PhoneCallManager.CallStateChanged += OnCallState;
        Say(CallSoundState.Ready);
    }

    private void OnCallState(object? sender, object args) => _wake.Cancel();

    private async void OnLine(PhoneLineWatcher sender, PhoneLineWatcherEventArgs args)
    {
        try
        {
            var line = await PhoneLine.FromIdAsync(args.LineId);

            if (line is null || !string.Equals(line.TransportDeviceId, _device?.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lock (_lines)
            {
                _lines[args.LineId] = line;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogDebug("A phone line could not be read: 0x{Result:X8}", exception.HResult);
        }
    }

    private void Forget(Guid line)
    {
        lock (_lines)
        {
            _lines.Remove(line);
        }
    }

    private PhoneLine? Line()
    {
        lock (_lines)
        {
            return _lines.Values.FirstOrDefault();
        }
    }

    // What the phone's line has now. The first call that rings or talks is the one shown.
    private async Task FollowAsync()
    {
        if (Line() is not { } line)
        {
            // The line comes a moment after the connection. One that stays away went with the phone.
            if (++_withoutLine > 15)
            {
                _logger.LogInformation("The phone's line went away");
                LetGo();
                Say(CallSoundState.Waiting);
            }

            return;
        }

        _withoutLine = 0;
        var calls = await line.GetAllActivePhoneCallsAsync();

        if (calls.OperationStatus == PhoneLineOperationStatus.ConnectionLost)
        {
            _logger.LogInformation("The phone's calls went away");
            LetGo();
            Say(CallSoundState.Waiting);
            return;
        }

        var call = calls.AllActivePhoneCalls.OrderBy(c => c.Status is PhoneCallStatus.Held).FirstOrDefault(c => StageOf(c.Status) is not null);

        if (call is null || StageOf(call.Status) is not { } stage)
        {
            _call = null;
            _keepOnPhone = false;
            Show(null);
            return;
        }

        if (Call?.Id != call.CallId)
        {
            _logger.LogInformation("A call on the phone: {Stage}", stage);
        }

        _call = call;

        // An Android phone keeps the sound until it is asked for; an iPhone moves it by itself.
        if (stage is CallStage.Talking or CallStage.Dialing && !_keepOnPhone && call.AudioDevice == PhoneCallAudioDevice.RemoteDevice && !await PlaceAsync(call, here: true))
        {
            _logger.LogInformation("The call's sound did not come to the PC");
            _keepOnPhone = true;
        }

        var info = await call.GetPhoneCallInfoAsync();
        var name = !string.IsNullOrWhiteSpace(info.DisplayName) ? info.DisplayName : info.PhoneNumber ?? string.Empty;
        var since = stage is CallStage.Talking or CallStage.Held ? Call is { Since: { } known } && Call.Id == call.CallId ? known : DateTimeOffset.Now : (DateTimeOffset?)null;
        Show(new OngoingCall(call.CallId, name, stage, call.AudioDevice == PhoneCallAudioDevice.LocalDevice, call.IsMuted, since));
    }

    private async Task<bool> DoAsync(string what, Func<PhoneCall, Task<bool>> action)
    {
        await _busy.WaitAsync();

        try
        {
            var done = _call is { } call && await action(call);
            _logger.LogInformation("Call: {What}: {Done}", what, done);
            return done;
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning("Call: {What} failed: 0x{Result:X8}", what, exception.HResult);
            return false;
        }
        finally
        {
            _busy.Release();
            _wake.Cancel();
        }
    }

    private async Task<IReadOnlyList<CallMicrophone>> MicrophonesAsync()
    {
        var found = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector(), [_bus]);
        return [.. found.Where(d => d.IsEnabled).Select(d => new CallMicrophone(d.Id, d.Properties.TryGetValue(_bus, out var bus) && bus is string text && text.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)))];
    }

    private void LetGo()
    {
        if (_device is not { } device)
        {
            return;
        }

        _device = null;
        _call = null;
        PhoneCallManager.CallStateChanged -= OnCallState;

        try
        {
            _watcher?.Stop();
            device.UnregisterApp();
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogDebug("Letting the phone's calls go failed: 0x{Result:X8}", exception.HResult);
        }

        _watcher = null;

        lock (_lines)
        {
            _lines.Clear();
        }

        Show(null);
    }

    private void Say(CallSoundState state)
    {
        if (state != State)
        {
            _logger.LogInformation("Calls on the PC: {State}", state);
            State = state;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Show(OngoingCall? call)
    {
        if (call != Call)
        {
            Call = call;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
