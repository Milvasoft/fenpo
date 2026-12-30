using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fenpo.App.Helpers;
using Fenpo.App.Services;
using Fenpo.Core.Network;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The connection check: one verdict, a line for each part of the way to the phone, and a report without personal
/// content to pass on.
/// </summary>
public sealed partial class ConnectionCheckViewModel : ObservableObject, IDisposable
{
    private readonly ConnectionCheckService _check;
    private readonly PhoneChannel _channel;
    private readonly LocalizationService _localization;
    private readonly DispatcherQueueTimer _poll = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private bool _busy;
    private bool _closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectionCheckViewModel"/> class.
    /// </summary>
    /// <param name="check">Check.</param>
    /// <param name="channel">Channels to the phone.</param>
    /// <param name="localization">Texts.</param>
    public ConnectionCheckViewModel(ConnectionCheckService check, PhoneChannel channel, LocalizationService localization)
    {
        _check = check;
        _channel = channel;
        _localization = localization;
        _channel.Ask();
        _poll.Interval = TimeSpan.FromSeconds(3);
        _poll.OnTick(() => _ = RefreshAsync(fresh: false));
        _poll.Start();
        _ = RefreshAsync(fresh: true);
    }

    /// <summary>Gets the lines.</summary>
    public ObservableCollection<CheckLineViewModel> Lines { get; } = [];

    /// <summary>Gets or sets the verdict's title.</summary>
    [ObservableProperty]
    public partial string VerdictTitle { get; set; } = string.Empty;

    /// <summary>Gets or sets what the verdict means.</summary>
    [ObservableProperty]
    public partial string VerdictText { get; set; } = string.Empty;

    /// <summary>Gets or sets the verdict's colour.</summary>
    [ObservableProperty]
    public partial CheckState VerdictState { get; set; } = CheckState.Neutral;

    /// <summary>Gets or sets a value indicating whether the report was just copied.</summary>
    [ObservableProperty]
    public partial bool ReportCopied { get; set; }

    /// <summary>Gets or sets what went wrong with a fix, or empty.</summary>
    [ObservableProperty]
    public partial string FixNotice { get; set; } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _closed = true;
        _poll.Stop();
    }

    /// <summary>
    /// Carries out a line's fix and looks again.
    /// </summary>
    /// <param name="fix">Fix without a screen of its own.</param>
    /// <returns>A task that completes when the lines are current.</returns>
    public async Task FixAsync(CheckFix fix)
    {
        FixNotice = string.Empty;

        if (!await _check.FixAsync(fix))
        {
            FixNotice = _localization.GetString(fix == CheckFix.AllowInFirewall ? "Check_FirewallNotChanged" : "Check_FixFailed");
        }

        await RefreshAsync(fresh: true);
    }

    [RelayCommand]
    private async Task CopyReportAsync()
    {
        var facts = await _check.ReadAsync();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";
        var package = new DataPackage();
        package.SetText(ConnectionCheck.Report(facts, version, $"Windows {Environment.OSVersion.Version}", DateTimeOffset.Now));
        Clipboard.SetContent(package);
        ReportCopied = true;
        await Task.Delay(TimeSpan.FromSeconds(3));
        ReportCopied = false;
    }

    [RelayCommand]
    private async Task CheckAgainAsync()
    {
        _channel.Ask();
        await RefreshAsync(fresh: true);
    }

    private async Task RefreshAsync(bool fresh)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;

        try
        {
            var facts = await _check.ReadAsync(fresh: fresh);

            if (_closed)
            {
                return;
            }

            var lines = ConnectionCheck.Lines(facts);
            var verdict = ConnectionCheck.Verdict(facts, lines);
            CheckLineViewModel.Update(Lines, lines, facts, _localization);
            VerdictTitle = _localization.GetString($"CheckVerdict_{verdict}");
            VerdictText = _localization.GetString($"CheckVerdict_{verdict}Text");
            VerdictState = verdict switch
            {
                CheckVerdict.Good => CheckState.Good,
                CheckVerdict.Partly => CheckState.Warning,
                CheckVerdict.NotConnected => CheckState.Bad,
                _ => CheckState.Neutral,
            };
        }
        finally
        {
            _busy = false;
        }
    }
}
