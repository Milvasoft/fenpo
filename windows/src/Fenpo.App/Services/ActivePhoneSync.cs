using Fenpo.Core.Devices;
using Fenpo.Core.Media;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Shows the player of the phone the pages show. Messages and contacts follow it in the Bluetooth service, what the PC
/// sends by itself in <see cref="PhoneChannel"/>.
/// </summary>
public sealed class ActivePhoneSync(IPhoneStatusSource status, CombinedMediaSource media, ILogger<ActivePhoneSync> logger) : IHostedService
{
    private readonly IPhoneStatusSource _status = status;
    private readonly CombinedMediaSource _media = media;
    private readonly ILogger<ActivePhoneSync> _logger = logger;

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _status.ActiveChanged += (sender, kind) => Apply(kind);
        Apply(_status.Active);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Apply(PhoneKind kind)
    {
        _media.Use(kind == PhoneKind.Iphone ? 0 : 1);
        _logger.LogInformation("Showing the {Phone}'s player", kind);
    }
}
