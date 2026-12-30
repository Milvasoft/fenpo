using Fenpo.Core.Api;
using Fenpo.Core.Settings;
using Fenpo.Protocol.V1;
using Google.Protobuf.WellKnownTypes;

namespace Fenpo.App.Services;

/// <summary>
/// The phone for programs on this PC that use the local API, and for "fenpo notify" in a script.
/// </summary>
public sealed class ApiPhone(PhoneChannel channel, ClipboardSync clipboard, PhoneActions actions, ISettingsStore settings, LocalizationService localization) : IApiPhone
{
    private const string _appId = "Fenpo.Script";

    private readonly PhoneChannel _channel = channel;
    private readonly ClipboardSync _clipboard = clipboard;
    private readonly PhoneActions _actions = actions;
    private readonly ISettingsStore _settings = settings;
    private readonly LocalizationService _localization = localization;

    /// <inheritdoc/>
    public async Task<bool?> SendTextAsync(string text) => Can(Capability.Clipboard) && _settings.Current.IsOn(AppPart.Clipboard) ? await _clipboard.SendTextAsync(text) : null;

    /// <inheritdoc/>
    public async Task<bool?> RingAsync() => _actions.CanRing ? await _actions.RingAsync() : null;

    /// <inheritdoc/>
    public async Task<bool?> NotifyAsync(string title, string text) => Can(Capability.PcNotifications)
        ? await _channel.SendAsync(new Envelope
        {
            PcNotification = new PcNotification
            {
                Id = "script-" + Guid.NewGuid().ToString("N"),
                AppId = _appId,
                AppName = _localization.GetString("Api_ScriptName"),
                Title = Shorten(title, 200),
                Text = Shorten(text, 1000),
                PostedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow),
            },
        })
        : null;

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private bool Can(Capability capability) => _channel.IsConnected && _channel.Supports(capability);
}
