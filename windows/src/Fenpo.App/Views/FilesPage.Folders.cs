using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Fenpo.App.Views;

/// <summary>
/// The phone's folders on the Files page: what the user does with the list, as in File Explorer.
/// </summary>
public sealed partial class FilesPage
{
    private IReadOnlyList<PhoneFileViewModel> SelectedOnPhone => [.. FolderList.SelectedItems.OfType<PhoneFileViewModel>()];

    private static string Text(string key) => App.GetService<LocalizationService>().GetString(key);

    private static PhoneFileViewModel? ItemOf(object source) => (source as FrameworkElement)?.DataContext as PhoneFileViewModel ?? (source as ListViewItem)?.Content as PhoneFileViewModel;

    private void OnFolderStepClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is PhoneFolderStep step)
        {
            _ = Folders.GoToAsync(step);
        }
    }

    private void OnFolderSelectionChanged(object sender, SelectionChangedEventArgs e) => CopyFromPhoneButton.IsEnabled = FolderList.SelectedItems.Count > 0;

    private void OnFolderItemShown(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is PhoneFileViewModel item)
        {
            _ = Folders.ShowThumbnailAsync(item);
        }
    }

    private void OnFolderDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemOf(e.OriginalSource) is { } item)
        {
            _ = Folders.OpenAsync(item);
        }
    }

    private void OnFolderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var selected = SelectedOnPhone;

        switch (e.Key)
        {
            case VirtualKey.Enter when selected.Count == 1:
                e.Handled = true;
                _ = Folders.OpenAsync(selected[0]);
                break;
            case VirtualKey.Back when Folders.Way.Count > 1:
                e.Handled = true;
                _ = Folders.GoToAsync(Folders.Way[^2]);
                break;
            case VirtualKey.F2 when selected is [{ CanChange: true } item]:
                e.Handled = true;
                _ = RenameOnPhoneAsync(item);
                break;
            case VirtualKey.Delete when selected.Count > 0 && selected.All(i => i.CanChange):
                e.Handled = true;
                _ = DeleteOnPhoneAsync(selected);
                break;
        }
    }

    private void OnFolderContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (ItemOf(args.OriginalSource) is not { } item)
        {
            return;
        }

        args.Handled = true;

        // On an item that is not selected the menu is about that one.
        if (!FolderList.SelectedItems.Contains(item))
        {
            FolderList.SelectedItem = item;
        }

        var selected = SelectedOnPhone;
        var menu = new MenuFlyout();

        void Add(string key, string glyph, bool enabled, Func<Task> action)
        {
            var entry = new MenuFlyoutItem { Text = Text(key), Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            entry.Click += (s, e) => _ = action();
            menu.Items.Add(entry);
        }

        Add("Folders_MenuOpen", "\uE8E5", selected.Count == 1, () => Folders.OpenAsync(item));
        Add("Folders_MenuCopy", "\uE896", true, () => Folders.CopyToPcAsync(selected));
        Add("Folders_MenuSaveTo", "\uE792", true, () => SaveFromPhoneAsync(selected));

        if (selected.All(i => i.CanChange))
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("Folders_MenuRename", "\uE8AC", selected.Count == 1, () => RenameOnPhoneAsync(item));
            Add("Folders_MenuDelete", "\uE74D", true, () => DeleteOnPhoneAsync(selected));
        }

        if (args.TryGetPosition(FolderList, out var point))
        {
            menu.ShowAt(FolderList, point);
        }
        else
        {
            menu.ShowAt((FrameworkElement)args.OriginalSource);
        }
    }

    private void OnCopyFromPhoneClick(object sender, RoutedEventArgs e) => _ = Folders.CopyToPcAsync(SelectedOnPhone);

    private void OnNewFolderClick(object sender, RoutedEventArgs e) => _ = NewFolderOnPhoneAsync();

    private async void OnAddToFolderClick(object sender, RoutedEventArgs e)
    {
        if (await PickFilesAsync() is { Count: > 0 } files)
        {
            await Folders.UploadAsync(files, Files);
        }
    }

    private void OnSyncFolderClick(object sender, RoutedEventArgs e) => _ = SyncFolderAsync();

    private void OnSyncNowClick(object sender, RoutedEventArgs e) => Synced.Sync((SyncedPairViewModel)((FrameworkElement)sender).Tag);

    private void OnSyncBackClick(object sender, RoutedEventArgs e) => Synced.BringBack((SyncedPairViewModel)((FrameworkElement)sender).Tag);

    private void OnSyncDeleteClick(object sender, RoutedEventArgs e) => Synced.DeleteMany((SyncedPairViewModel)((FrameworkElement)sender).Tag);

    private void OnSyncEndClick(object sender, RoutedEventArgs e) => Synced.Remove((SyncedPairViewModel)((FrameworkElement)sender).Tag);

    // Says what syncing means before the first file moves.
    private async Task SyncFolderAsync()
    {
        var folder = Folders.Way[^1];
        var localization = App.GetService<LocalizationService>();

        if (await Dialog(localization.Format("Sync_AskTitle", folder.Name), Text("Sync_AskText"), Text("Sync_AskConfirm")).ShowAsync() != ContentDialogResult.Primary || await PickFolderAsync() is not { } target)
        {
            return;
        }

        if (Synced.Add(folder, target) is { Length: > 0 } problem)
        {
            await new ContentDialog { Title = localization.Format("Sync_AskTitle", folder.Name), Content = new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap }, CloseButtonText = Text("Sync_ProblemClose"), XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
        }
    }

    private async Task SaveFromPhoneAsync(IReadOnlyList<PhoneFileViewModel> items)
    {
        if (await PickFolderAsync() is { } folder)
        {
            await Folders.CopyAsync(items, folder, listed: true);
        }
    }

    private static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    private async Task NewFolderOnPhoneAsync()
    {
        if (await AskNameAsync("Folders_NewTitle", "Folders_NewConfirm", string.Empty) is { } name)
        {
            await Folders.CreateFolderAsync(name);
        }
    }

    private async Task RenameOnPhoneAsync(PhoneFileViewModel item)
    {
        if (await AskNameAsync("Folders_RenameTitle", "Folders_RenameConfirm", item.Name) is { } name && name != item.Name)
        {
            await Folders.RenameAsync(item, name);
        }
    }

    private async Task DeleteOnPhoneAsync(IReadOnlyList<PhoneFileViewModel> items)
    {
        var localization = App.GetService<LocalizationService>();
        var dialog = Dialog(items.Count == 1 ? localization.Format("Folders_DeleteOne", items[0].Name) : localization.Format("Folders_DeleteMany", items.Count), Text("Folders_DeleteText"), Text("Folders_DeleteConfirm"));
        dialog.DefaultButton = ContentDialogButton.Close;

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await Folders.DeleteAsync(items);
        }
    }

    // Null when the user changed their mind.
    private async Task<string?> AskNameAsync(string title, string confirm, string current)
    {
        var name = new TextBox { Header = Text("Folders_Name"), Text = current, MinWidth = 320 };

        // Without the ending, as File Explorer does.
        name.Select(0, Path.GetFileNameWithoutExtension(current).Length);
        var dialog = Dialog(Text(title), name, Text(confirm));

        bool Valid() => name.Text.Trim() is { Length: > 0 } text && text is not ("." or "..") && !text.Contains('/');
        dialog.IsPrimaryButtonEnabled = Valid();
        name.TextChanged += (s, e) => dialog.IsPrimaryButtonEnabled = Valid();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? name.Text.Trim() : null;
    }

    private ContentDialog Dialog(string title, object content, string confirm) => new()
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = title,
        Content = content,
        PrimaryButtonText = confirm,
        CloseButtonText = Text("Forget_Cancel"),
        DefaultButton = ContentDialogButton.Primary,
    };

    // Dragged to File Explorer or the desktop: the files come from the phone once they are dropped.
    private void OnFolderDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<PhoneFileViewModel>().ToList();
        e.Data.Properties.Add(_fromPhone, true);
        OfferCopies(e.Data, DragCopies.Files, folder => Folders.CopyAsync(items, folder, listed: false));
    }

    private const string _fromPhone = "FenpoPhoneFolder";

    private static bool IsFromPhone(DataPackageView data) => data.Properties.ContainsKey(_fromPhone);

    private void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if (!Folders.CanAdd || IsFromPhone(e.DataView) || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = App.GetService<LocalizationService>().Format("Folders_DropCaption", Folders.Way[^1].Name);
    }

    private async void OnFolderDrop(object sender, DragEventArgs e)
    {
        if (!Folders.CanAdd || IsFromPhone(e.DataView) || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();

        // A folder is answered as one that was dropped on the area above.
        await Folders.UploadAsync([.. items.Select(i => i.Path).Where(p => p.Length > 0)], Files);
    }
}
