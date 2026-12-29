using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Fenpo.Core.Commands;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Fenpo.App.Views;

/// <summary>
/// Adds or changes a command the phone can start.
/// </summary>
public sealed partial class PcCommandDialog : ContentDialog
{
    private readonly PcCommandsViewModel _commands;
    private readonly string? _id;
    private readonly bool _isSleep;

    /// <summary>
    /// Initializes a new instance of the <see cref="PcCommandDialog"/> class.
    /// </summary>
    /// <param name="commands">The list it saves to.</param>
    /// <param name="entry">Command to start from, or null for an empty one.</param>
    public PcCommandDialog(PcCommandsViewModel commands, PcCommandEntry? entry)
    {
        _commands = commands;
        _id = entry?.Id;
        _isSleep = entry?.Target == PcCommands.Sleep;
        InitializeComponent();
        NameBox.Text = entry?.Name ?? string.Empty;
        TargetBox.Text = entry?.Target ?? string.Empty;
        ArgumentsBox.Text = entry?.Arguments ?? string.Empty;
        ConfirmBox.IsChecked = entry?.Confirm ?? false;
        LockedBox.IsChecked = entry?.WhenLocked ?? false;
        TargetRow.Visibility = _isSleep ? Visibility.Collapsed : Visibility.Visible;
        ArgumentsBox.Visibility = TargetRow.Visibility;
        Check();
    }

    private PcCommandEntry? Entry => PcCommands.Create(_id, NameBox.Text, TargetBox.Text, ArgumentsBox.Text, ConfirmBox.IsChecked == true, LockedBox.IsChecked == true);

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Check();

    private void Check()
    {
        IsPrimaryButtonEnabled = Entry is not null;
        IsSecondaryButtonEnabled = Entry is not null;
    }

    private void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (Entry is { } entry)
        {
            _commands.Save(entry);
        }
    }

    // The dialog stays open: what does not start can be put right.
    private void OnTryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        Notice.Text = App.GetService<LocalizationService>().GetString("CommandDialog_Failed");
        Notice.Visibility = Entry is { } entry && !_commands.Try(entry) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Desktop };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));

        if (await picker.PickSingleFileAsync() is { } file)
        {
            TargetBox.Text = file.Path;

            if (NameBox.Text.Length == 0)
            {
                NameBox.Text = file.DisplayName;
            }
        }
    }
}
