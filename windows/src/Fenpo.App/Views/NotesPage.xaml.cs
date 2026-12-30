using Fenpo.App.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using Windows.UI.Core;

namespace Fenpo.App.Views;

/// <summary>
/// Notes to yourself, on the PC and the phone.
/// </summary>
public sealed partial class NotesPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotesPage"/> class.
    /// </summary>
    public NotesPage()
    {
        ViewModel = App.GetService<NotesViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// Gets the view model.
    /// </summary>
    public NotesViewModel ViewModel { get; }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }

    private static NoteRowViewModel RowOf(object sender) => (NoteRowViewModel)((FrameworkElement)sender).Tag;

    private void OnCopyClick(object sender, RoutedEventArgs e) => ViewModel.Copy(RowOf(sender));

    private void OnDeleteClick(object sender, RoutedEventArgs e) => ViewModel.Delete(RowOf(sender));

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        ViewModel.Edit(RowOf(sender));
        DraftBox.Focus(FocusState.Programmatic);
        DraftBox.Select(DraftBox.Text.Length, 0);
    }

    // Enter is a new line; with Ctrl it saves.
    private void OnDraftKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            ViewModel.SaveCommand.Execute(null);
        }
    }
}
