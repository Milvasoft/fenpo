using System.Collections.ObjectModel;
using Fenpo.App.ViewModels;
using Fenpo.App.Views;
using Fenpo.Core.Network;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Controls;

/// <summary>
/// Lines of the connection check with their fix buttons. Fixes that open a screen are done here, the others by the
/// owner.
/// </summary>
public sealed partial class CheckLines : UserControl
{
    /// <summary>Identifies <see cref="Lines"/>.</summary>
    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(nameof(Lines), typeof(ObservableCollection<CheckLineViewModel>), typeof(CheckLines), new PropertyMetadata(null));

    /// <summary>
    /// Initializes a new instance of the <see cref="CheckLines"/> class.
    /// </summary>
    public CheckLines()
    {
        InitializeComponent();
    }

    /// <summary>Gets or sets the lines.</summary>
    public ObservableCollection<CheckLineViewModel>? Lines
    {
        get => (ObservableCollection<CheckLineViewModel>?)GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    /// <summary>Gets or sets what carries out a fix without a screen of its own.</summary>
    public Func<CheckFix, Task>? Fix { get; set; }

    private async void OnFixClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CheckLineViewModel line } button)
        {
            return;
        }

        switch (line.Fix)
        {
            case CheckFix.Pair:
                App.GetService<MainWindow>().ShowPairing();
                break;

            case CheckFix.Repair:
                await PhoneDialogs.RepairAsync(this);
                break;

            default:
                button.IsEnabled = false;

                if (Fix is { } fix)
                {
                    await fix(line.Fix);
                }

                button.IsEnabled = true;
                break;
        }
    }
}
