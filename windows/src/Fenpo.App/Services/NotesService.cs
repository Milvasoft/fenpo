using Fenpo.Core.Notes;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fenpo.App.Services;

/// <summary>
/// Keeps the notes on this PC and on the phones the same (protocol/README.md, Notes to yourself).
/// </summary>
/// <param name="channel">Channel to the phone.</param>
/// <param name="storage">Encrypted files.</param>
/// <param name="settings">Settings.</param>
/// <param name="logger">Logger.</param>
public sealed class NotesService(PhoneChannel channel, PrivateStorage storage, ISettingsStore settings, ILogger<NotesService> logger) : IHostedService
{
    private readonly PhoneChannel _channel = channel;
    private readonly ISettingsStore _settings = settings;
    private readonly ILogger<NotesService> _logger = logger;
    private readonly NoteBook _book = new(storage.Open<List<StoredNote>>("notes"), TimeProvider.System, Environment.MachineName);
    private bool _on = settings.Current.IsOn(AppPart.Notes);

    /// <summary>
    /// Raised when the list changed, also from a phone.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Gets the notes, the last changed first.
    /// </summary>
    public IReadOnlyList<StoredNote> Items => _book.Items;

    /// <summary>
    /// Gets a value indicating whether a phone that keeps notes too is connected.
    /// </summary>
    public bool PhoneTakesNotes => _channel.AnyOffers(Capability.Notes);

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _channel.HelloReceived += (sender, hello) =>
        {
            if (hello.OverWifi && _on && hello.Envelope.Hello.Capabilities.Contains(Capability.Notes))
            {
                _ = AnswerAsync(hello);
            }
        };
        _channel.MessageReceived += (sender, message) =>
        {
            if (message.Envelope.BodyCase == Envelope.BodyOneofCase.Notes && _on)
            {
                Take(message.Envelope.Notes);
            }
        };
        _settings.Changed += (sender, current) =>
        {
            var on = current.IsOn(AppPart.Notes);

            if (on != _on)
            {
                _on = on;
                _ = on ? SendAllAsync() : Task.CompletedTask;
            }
        };
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Writes a note or changes one; an empty text deletes it.
    /// </summary>
    /// <param name="id">The note, or null for a new one.</param>
    /// <param name="text">Text.</param>
    public void Write(string? id, string text) => Tell(_book.Write(id, text));

    /// <summary>
    /// Deletes a note on both sides.
    /// </summary>
    /// <param name="id">The note.</param>
    public void Delete(string id) => Tell(_book.Delete(id));

    /// <summary>
    /// Brings a note back that was just deleted.
    /// </summary>
    /// <param name="note">The note as it was.</param>
    public void Restore(StoredNote note) => Tell(_book.Write(note.Id, note.Text));

    private void Take(Protocol.V1.Notes notes)
    {
        try
        {
            if (_book.Take(notes.Notes_))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The phone's notes could not be kept: {Reason}", exception.Message);
        }
    }

    private void Tell(StoredNote? note)
    {
        if (note is not null)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            _ = SendAsync(NoteBook.ToMessage([note]));
        }
    }

    // Only over Wi‑Fi. A phone that is away gets everything once it comes.
    private async Task AnswerAsync(ChannelMessage hello)
    {
        foreach (var part in _book.AllInParts())
        {
            await _channel.ReplyAsync(hello, new Envelope { Notes = part });
        }
    }

    private async Task SendAllAsync()
    {
        foreach (var part in _book.AllInParts())
        {
            await SendAsync(part);
        }
    }

    private Task SendAsync(Protocol.V1.Notes notes) => _channel.SendOverWifiIfUpAsync(Capability.Notes, new Envelope { Notes = notes });
}
