using Fenpo.App.Helpers;
using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Fenpo.App.Views;

/// <summary>
/// The messengers' chats next to the text messages.
/// </summary>
public sealed partial class ChatsView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChatsView"/> class.
    /// </summary>
    public ChatsView()
    {
        ViewModel = App.GetService<ChatsViewModel>();
        InitializeComponent();
        ViewModel.Bubbles.CollectionChanged += (sender, e) => DispatcherQueue.Post(() => ThreadScroller.ChangeView(null, ThreadScroller.ScrollableHeight, null, disableAnimation: true));
    }

    /// <summary>
    /// Gets the chats.
    /// </summary>
    public ChatsViewModel ViewModel { get; }

    // Enter sends, as in the text messages.
    private void OnDraftKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.SendCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.SendCommand.Execute(null);
        }
    }
}
