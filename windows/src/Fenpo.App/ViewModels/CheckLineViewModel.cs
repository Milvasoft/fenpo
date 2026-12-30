using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.App.Services;
using Fenpo.Core.Network;

namespace Fenpo.App.ViewModels;

/// <summary>
/// One line of the connection check as the screens show it.
/// </summary>
public sealed partial class CheckLineViewModel : ObservableObject
{
    private readonly LocalizationService _localization;

    /// <summary>
    /// Initializes a new instance of the <see cref="CheckLineViewModel"/> class.
    /// </summary>
    /// <param name="line">Line.</param>
    /// <param name="facts">What it was worked out from (answer time).</param>
    /// <param name="localization">Texts.</param>
    public CheckLineViewModel(CheckLine line, ConnectionFacts facts, LocalizationService localization)
    {
        _localization = localization;
        Subject = line.Subject;
        Title = localization.GetString($"Check_{line.Subject}");
        Show(line, facts);
    }

    /// <summary>Gets what the line looks at.</summary>
    public CheckSubject Subject { get; }

    /// <summary>Gets the title ("Güvenlik duvarı").</summary>
    public string Title { get; }

    /// <summary>Gets or sets what is so and what to do.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets when it last worked, or empty.</summary>
    [ObservableProperty]
    public partial string LastGood { get; set; } = string.Empty;

    /// <summary>Gets or sets how it came out.</summary>
    [ObservableProperty]
    public partial CheckState State { get; set; }

    /// <summary>Gets or sets the fix.</summary>
    [ObservableProperty]
    public partial CheckFix Fix { get; set; }

    /// <summary>Gets or sets the fix button's text, or empty when there is none.</summary>
    [ObservableProperty]
    public partial string FixText { get; set; } = string.Empty;

    /// <summary>
    /// Shows a newer state of the same line, so the list does not flicker.
    /// </summary>
    /// <param name="line">Line.</param>
    /// <param name="facts">What it was worked out from.</param>
    public void Show(CheckLine line, ConnectionFacts facts)
    {
        State = line.State;
        Fix = line.Fix;
        FixText = line.Fix == CheckFix.None ? string.Empty : _localization.GetString($"CheckFix_{line.Fix}");
        Text = line.Result == CheckResult.AppOnWifi && facts.RoundTrip is { } time
            ? _localization.Format("CheckResult_AppOnWifiTime", Math.Max(1, (int)time.TotalMilliseconds))
            : _localization.GetString($"CheckResult_{line.Result}");
        LastGood = line.LastGood is { } at ? _localization.Format("Check_LastGood", NotificationRowViewModel.RelativeTime(at, _localization)) : string.Empty;
    }

    /// <summary>
    /// Brings a list of lines up to date.
    /// </summary>
    /// <param name="shown">List on the screen.</param>
    /// <param name="lines">Lines as they are now.</param>
    /// <param name="facts">What they were worked out from.</param>
    /// <param name="localization">Texts.</param>
    public static void Update(System.Collections.ObjectModel.ObservableCollection<CheckLineViewModel> shown, IReadOnlyList<CheckLine> lines, ConnectionFacts facts, LocalizationService localization)
    {
        if (shown.Count == lines.Count && shown.Zip(lines).All(pair => pair.First.Subject == pair.Second.Subject))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                shown[i].Show(lines[i], facts);
            }

            return;
        }

        shown.Clear();

        foreach (var line in lines)
        {
            shown.Add(new CheckLineViewModel(line, facts, localization));
        }
    }
}
