using System.ComponentModel;
using System.Diagnostics;
using Fenpo.Core.Media;
using Fenpo.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// The iPhone's own screen mirroring on the PC, with its sound and without Fenpo on the phone. A separate program receives
/// it (DECISIONS #84); Fenpo only starts and ends that.
/// </summary>
/// <param name="settings">Settings.</param>
/// <param name="logger">Logger.</param>
public sealed class IphoneScreenService(ISettingsStore settings, ILogger<IphoneScreenService> logger) : IHostedService
{
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<IphoneScreenService> _logger = logger;
    private readonly Lock _lock = new();
    private Process? _running;

    /// <summary>
    /// Raised from any thread when the program starts or ends.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets a value indicating whether the page offers it. Published builds do not until it is approved (DECISIONS #84).</summary>
#if FENPO_RELEASE
    public static bool IsOffered => false;
#else
    public static bool IsOffered => true;
#endif

    /// <summary>Gets the page the user gets the program from.</summary>
    public static Uri Page { get; } = new("https://github.com/leapbtw/uxplay-windows/releases/latest");

    /// <summary>
    /// Gets the program; <see langword="null"/> when there is none.
    /// </summary>
    public ScreenReceiver? Program => ScreenReceiver.Find(_settings.Current.ScreenReceiver, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.MachineName, File.Exists);

    /// <summary>
    /// Gets a value indicating whether Fenpo started it and it runs.
    /// </summary>
    public bool Running => _running is not null;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        End();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Starts the program.
    /// </summary>
    /// <returns>True when it runs.</returns>
    public bool Begin()
    {
        lock (_lock)
        {
            if (_running is not null)
            {
                return true;
            }

            if (Program is not { } program)
            {
                return false;
            }

            try
            {
                var process = Process.Start(new ProcessStartInfo(program.Path, program.Arguments) { WorkingDirectory = Path.GetDirectoryName(program.Path), CreateNoWindow = true });

                if (process is null)
                {
                    return false;
                }

                _running = process;
                process.EnableRaisingEvents = true;
                process.Exited += (sender, e) => OnEnded(process);
                _logger.LogInformation("The screen receiver started: {Name}", Path.GetFileName(program.Path));
            }
            catch (Win32Exception exception)
            {
                _logger.LogWarning("The screen receiver did not start: {Reason}", exception.Message);
                return false;
            }
        }

        // It may have ended before anybody listened.
        if (_running is { HasExited: true } gone)
        {
            OnEnded(gone);
            return false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Ends it. One that the user started is left alone.
    /// </summary>
    public void End()
    {
        Process? process;

        lock (_lock)
        {
            process = _running;
            _running = null;
        }

        if (process is null)
        {
            return;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            _logger.LogInformation("The screen receiver had ended already: {Reason}", exception.Message);
        }

        process.Dispose();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnEnded(Process process)
    {
        lock (_lock)
        {
            if (_running != process)
            {
                return;
            }

            _running = null;
        }

        _logger.LogInformation("The screen receiver ended");
        process.Dispose();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
