using Fenpo.App.Helpers;
using Fenpo.Core.Channel;
using Fenpo.Core.Media;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// The phone as one more screen of the PC (DECISIONS #83). The screen itself comes from the Virtual Display Driver, which
/// the user installs once; it is part of the desktop only while a phone shows it.
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="setup">Sets the driver up.</param>
/// <param name="identity">What the PC says about itself.</param>
/// <param name="logger">Logger.</param>
public sealed class ExtraScreenService(PhoneChannel channel, DriverSetup setup, PcIdentity identity, ILogger<ExtraScreenService> logger) : IHostedService
{
    private static readonly TimeSpan _appearsWithin = TimeSpan.FromSeconds(5);

    private readonly PhoneChannel _channel = channel;
    private readonly DriverSetup _setup = setup;
    private readonly PcIdentity _identity = identity;
    private readonly ILogger<ExtraScreenService> _logger = logger;

    /// <summary>
    /// Raised from any thread when the driver came or went.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets a value indicating whether the driver is there.
    /// </summary>
    public bool IsInstalled => _identity.ExtraScreen;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // A Fenpo that ended without saying goodbye left the screen on: windows would open where nobody sees them.
        _identity.ExtraScreen = AddedScreen.IsInstalled;
        Remove();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Remove();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Downloads and installs the driver.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> InstallAsync()
    {
        var result = await _setup.InstallAsync(DriverPackage.Screen);

        // Windows joins a new screen to the desktop at once, a moment after the driver is there.
        for (var i = 0; result == SetupResult.Done && i < 20 && AddedScreen.Attached is null; i++)
        {
            await Task.Delay(250);
        }

        Look();
        return result == SetupResult.Done && !IsInstalled ? SetupResult.AfterRestart : result;
    }

    /// <summary>
    /// Removes the driver.
    /// </summary>
    /// <returns>How it ended.</returns>
    public async Task<SetupResult> UninstallAsync()
    {
        var result = await _setup.RemoveScreenAsync();
        Look();
        return result;
    }

    /// <summary>
    /// Adds the screen.
    /// </summary>
    /// <param name="width">The phone's width, as it is held.</param>
    /// <param name="height">Its height.</param>
    /// <returns>Its name in Windows; <see langword="null"/> when that did not work.</returns>
    public async Task<string?> AddAsync(uint width, uint height)
    {
        if (ExtraScreen.Choose(AddedScreen.Sizes(), width, height) is not { } size || !AddedScreen.Attach(size.Width, size.Height))
        {
            _logger.LogWarning("The added screen could not be joined");
            return null;
        }

        for (var waited = TimeSpan.Zero; waited < _appearsWithin; waited += TimeSpan.FromMilliseconds(100))
        {
            if (AddedScreen.Attached is { } name && Monitors.All().Any(m => m.Device == name))
            {
                _logger.LogInformation("Screen added for the phone: {Width}x{Height}", size.Width, size.Height);
                return name;
            }

            await Task.Delay(100);
        }

        _logger.LogWarning("The added screen did not appear");
        Remove();
        return null;
    }

    /// <summary>
    /// Takes it away again.
    /// </summary>
    public void Remove()
    {
        if (AddedScreen.Attached is not null)
        {
            _logger.LogInformation("Screen taken away: {Done}", AddedScreen.Detach());
        }
    }

    private void Look()
    {
        Remove();

        if (AddedScreen.IsInstalled != _identity.ExtraScreen)
        {
            _identity.ExtraScreen = !_identity.ExtraScreen;
            _ = _channel.SendToEveryAsync(Capability.Notes, new Envelope { Hello = PcHello.Create(_identity) });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
