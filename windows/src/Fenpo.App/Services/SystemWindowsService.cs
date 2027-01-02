using System.Diagnostics;
using Fenpo.App.Helpers;
using Fenpo.Core.Settings;
using Fenpo.Core.SystemWindows;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace Fenpo.App.Services;

/// <summary>
/// The lock screen, Windows Hello and Windows' question for administrator rights from a phone (DECISIONS #102): sets up the
/// system helper when the user wants it, and connects to it for the phones the user picked.
/// </summary>
/// <param name="settings">Settings.</param>
/// <param name="setup">Installs the helper.</param>
/// <param name="logger">Logger.</param>
public sealed class SystemWindowsService(ISettingsStore settings, DriverSetup setup, ILogger<SystemWindowsService> logger) : IHostedService
{
    /// <summary>
    /// The helper's file, next to Fenpo.exe and where it is installed.
    /// </summary>
    public const string ProgramName = "Fenpo.SystemWindows.exe";

    private static readonly TimeSpan _again = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _idle = TimeSpan.FromMinutes(1);

    private readonly ISettingsStore _settings = settings;
    private readonly DriverSetup _setup = setup;
    private readonly ILogger<SystemWindowsService> _logger = logger;
    private readonly Lock _lock = new();
    private SystemWay? _input;
    private Timer? _ending;
    private long _used;
    private long _failed = -1;
    private volatile bool _ready;

    /// <summary>
    /// Raised from any thread when the helper came or went.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the helper is installed.
    /// </summary>
    public bool IsInstalled { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the installed helper is older than the one this Fenpo brings, or belongs to a Fenpo
    /// from another place.
    /// </summary>
    public bool NeedsUpdate { get; private set; }

    private static string InstalledPath => Path.Combine(DriverSetup.Folder, ProgramName);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Read();
        _ending = new Timer(_ => EndIdle(), null, _idle, _idle);
        _settings.Changed += OnSettingsChanged;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _settings.Changed -= OnSettingsChanged;
        _ending?.Dispose();
        EndInput();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Installs or updates the helper; Windows asks the user for administrator approval.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> InstallAsync()
    {
        EndInput();
        var result = await _setup.InstallSystemHelperAsync(Package.Current.Id.FamilyName);
        Look();
        return result == SetupResult.Done && !_ready ? SetupResult.Failed : result;
    }

    /// <summary>
    /// Removes the helper and forgets which phones might use it.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> UninstallAsync()
    {
        EndInput();
        var result = await _setup.RemoveSystemHelperAsync();

        if (result == SetupResult.Done)
        {
            _settings.Update(s => s with { SystemWindowsPhones = [] });
        }

        Look();
        return result;
    }

    /// <summary>
    /// Says whether a phone may use these windows now.
    /// </summary>
    /// <param name="phone">Its id.</param>
    /// <returns>True when its user allowed it here and the helper is there.</returns>
    public bool Allows(string phone) => _ready && _settings.Current.SystemWindowsPhones.Contains(phone);

    /// <summary>
    /// Gets the way for a phone's input.
    /// </summary>
    /// <param name="phone">Its id.</param>
    /// <returns>The connection, or null for the usual way.</returns>
    public SystemWay? InputOf(string phone)
    {
        if (!Allows(phone))
        {
            return null;
        }

        lock (_lock)
        {
            _used = Stopwatch.GetTimestamp();

            if (_input is { IsOpen: true })
            {
                return _input;
            }

            _input?.Dispose();
            _input = null;

            // Each try can hold the phone's input up.
            if (_failed >= 0 && Stopwatch.GetElapsedTime(_failed) < _again)
            {
                return null;
            }

            _input = SystemWay.Open();
            _failed = _input is null ? Stopwatch.GetTimestamp() : -1;
            _logger.LogInformation("The system helper {State}", _input is null ? "could not be reached" : "takes the phone's input");
            return _input;
        }
    }

    /// <summary>
    /// Opens a connection for pictures; the caller ends it.
    /// </summary>
    /// <param name="phone">The phone that looks.</param>
    /// <returns>The connection, or null.</returns>
    public SystemWay? OpenPictures(string phone)
    {
        var way = Allows(phone) ? SystemWay.Open() : null;
        _logger.LogInformation("The system helper {State}", way is null ? "shows nothing" : "shows a protected desktop");
        return way;
    }

    private void OnSettingsChanged(object? sender, AppSettings current)
    {
        if (current.SystemWindowsPhones.Count == 0 || !current.PcInputEnabled)
        {
            EndInput();
        }
    }

    private void EndIdle()
    {
        lock (_lock)
        {
            if (_input is not null && Stopwatch.GetElapsedTime(_used) > _idle)
            {
                EndInput();
            }
        }
    }

    private void EndInput()
    {
        lock (_lock)
        {
            _input?.Dispose();
            _input = null;
            _failed = -1;
        }
    }

    private void Look()
    {
        Read();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Read()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{SystemWire.ServiceName}");
            var command = key?.GetValue("ImagePath") as string;
            IsInstalled = command is not null && File.Exists(InstalledPath);
            var mine = IsInstalled && command!.EndsWith($" {Package.Current.Id.FamilyName}", StringComparison.OrdinalIgnoreCase);
            NeedsUpdate = IsInstalled && (!mine || VersionOf(InstalledPath) < VersionOf(Path.Combine(AppContext.BaseDirectory, ProgramName)));
            _ready = mine;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _logger.LogWarning("The system helper cannot be looked up: {Reason}", exception.Message);
            (IsInstalled, NeedsUpdate, _ready) = (false, false, false);
        }
    }

    private static Version VersionOf(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
    }
}
