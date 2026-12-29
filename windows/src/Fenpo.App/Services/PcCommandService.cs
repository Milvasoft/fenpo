using System.Diagnostics;
using Fenpo.Core.Commands;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Lets the phone in use start the commands the user defined here (pc_command.proto). The phone picks one by its id;
/// what it runs stays on the PC.
/// </summary>
public sealed class PcCommandService(PhoneChannel channel, ISettingsStore settings, ILogger<PcCommandService> logger) : IHostedService
{
    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<PcCommandService> _logger = logger;
    private IReadOnlyList<PcCommandEntry> _sent = [];

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sent = _settings.Current.PcCommands;
        _channel.HelloReceived += (sender, hello) => _ = _channel.ReplyAsync(hello, List());
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.RunPcCommand)
            {
                _ = RunAsync(message);
            }
        };
        _settings.Changed += (sender, current) =>
        {
            if (!current.PcCommands.SequenceEqual(_sent))
            {
                _sent = current.PcCommands;
                _ = _channel.SendAsync(List());
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Starts a command, for the phone and for "Try it" in the settings.
    /// </summary>
    /// <param name="command">Command.</param>
    /// <returns>False when Windows could not start it.</returns>
    public bool Start(PcCommandEntry command)
    {
        try
        {
            if (command.Target == PcCommands.Sleep)
            {
                // The answer to the phone goes out first.
                _ = Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => NativeMethods.SetSuspendState(false, false, false), TaskScheduler.Default);
                return true;
            }

            var folder = Path.IsPathFullyQualified(command.Target) ? Path.GetDirectoryName(command.Target) : null;
            using var process = Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(command.Target), command.Arguments) { UseShellExecute = true, WorkingDirectory = folder ?? string.Empty });
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Starting {Name} failed: {Reason}", command.Name, exception.Message);
            return false;
        }
    }

    private Envelope List() => new() { PcCommandList = PcCommands.ListFor(_settings.Current.PcCommands) };

    private async Task RunAsync(ChannelMessage message)
    {
        var id = message.Envelope.RunPcCommand.Id;
        var (command, outcome) = PcCommands.Decide(_settings.Current.PcCommands, id, NativeMethods.IsLocked());

        if (command is not null && !Start(command))
        {
            outcome = PcCommandOutcome.Failed;
        }

        _logger.LogInformation("{Phone} asked for command {Name}: {Outcome}", message.Device.Name, command?.Name ?? id, outcome);
        await _channel.ReplyAsync(message, new Envelope { PcCommandResult = new PcCommandResult { Id = id, Outcome = outcome } });
    }
}
