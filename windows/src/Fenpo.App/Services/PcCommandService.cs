using System.Diagnostics;
using Fenpo.App.Helpers;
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

    /// <summary>
    /// Raised with the name of a command a phone started.
    /// </summary>
    public event EventHandler<string>? Ran;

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
                _ = _channel.SendToEveryAsync(Capability.Notes, List());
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
            switch (command.Target)
            {
                case PcCommands.Keys:
                    return CommandKeys.Read(command.Arguments) is { } keys && Press(keys);
                case PcCommands.Text:
                    InputInjector.Type(command.Arguments);
                    return true;
                case PcCommands.PlayPause:
                    return Press(new KeyCombination([], 0xB3)); // VK_MEDIA_PLAY_PAUSE
                case PcCommands.Mute:
                    return Press(new KeyCombination([], 0xAD)); // VK_VOLUME_MUTE
                case PcCommands.Lock:
                    return NativeMethods.LockWorkStation();
            }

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

    private static bool Press(KeyCombination keys)
    {
        foreach (var held in keys.Modifiers)
        {
            InputInjector.Key(held, down: true);
        }

        InputInjector.Key(keys.Key, down: true);
        InputInjector.Key(keys.Key, down: false);

        foreach (var held in keys.Modifiers.Reverse())
        {
            InputInjector.Key(held, down: false);
        }

        return true;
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

        if (outcome == PcCommandOutcome.Started && command is not null)
        {
            Ran?.Invoke(this, command.Name);
        }

        _logger.LogInformation("{Phone} asked for command {Name}: {Outcome}", message.Device.Name, command?.Name ?? id, outcome);
        await _channel.ReplyAsync(message, new Envelope { PcCommandResult = new PcCommandResult { Id = id, Outcome = outcome } });
    }
}
