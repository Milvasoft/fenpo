using Fenpo.App.Services;
using Fenpo.App.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Fenpo.App.Views;

/// <summary>
/// Files and photos page.
/// </summary>
public sealed partial class FilesPage : Page
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FilesPage"/> class.
    /// </summary>
    public FilesPage()
    {
        ViewModel = App.GetService<AppFeatureViewModel>();
        Files = App.GetService<FilesViewModel>();
        Photos = App.GetService<PhotosViewModel>();
        Folders = App.GetService<PhoneFoldersViewModel>();
        Capture = App.GetService<CaptureViewModel>();
        Synced = App.GetService<FolderSyncViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// Gets the phone's photos.
    /// </summary>
    public PhotosViewModel Photos { get; }

    /// <summary>
    /// Gets the phone's folders.
    /// </summary>
    public PhoneFoldersViewModel Folders { get; }

    /// <summary>
    /// Gets the synced folders.
    /// </summary>
    public FolderSyncViewModel Synced { get; }

    /// <summary>
    /// Gets what the phone takes for the PC.
    /// </summary>
    public CaptureViewModel Capture { get; }

    /// <summary>
    /// Gets the view model (is the phone app connected).
    /// </summary>
    public AppFeatureViewModel ViewModel { get; }

    /// <summary>
    /// Gets the transfers view model.
    /// </summary>
    public FilesViewModel Files { get; }

    /// <summary>
    /// Lets the user pick files and sends them to the phone.
    /// </summary>
    /// <returns>A task that completes when the offer went out or the picker was closed.</returns>
    public async Task PickAndSendAsync()
    {
        if (await PickFilesAsync() is { Count: > 0 } files)
        {
            await Files.SendAsync(files);
        }
    }

    /// <inheritdoc/>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
        Files.Dispose();
        Photos.Dispose();
        Synced.Dispose();
        Folders.Dispose();
        Capture.Dispose();
    }

    internal static async Task<IReadOnlyList<string>> PickFilesAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.GetService<MainWindow>()));
        return [.. (await picker.PickMultipleFilesAsync()).Select(f => f.Path)];
    }

    private void OnPhotoClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PhotoItemViewModel item)
        {
            _ = Photos.OpenAsync(item);
        }
    }

    // A photo dragged to File Explorer or the desktop: the original comes from the phone once it is dropped.
    private void OnPhotosDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<PhotoItemViewModel>().ToList();

        if (items.Count == 0)
        {
            e.Cancel = true;
            return;
        }

        OfferCopies(e.Data, DragCopies.Photos, folder => Photos.CopyAsync(items, folder, listed: false));
    }

    // Copies what is dragged to a new folder of Fenpo's when it is dropped, for the program it was dropped on.
    private static void OfferCopies(DataPackage data, string kind, Func<string, Task<IReadOnlyList<string>>> copy)
    {
        data.RequestedOperation = DataPackageOperation.Copy;
        data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();

            try
            {
                var items = new List<IStorageItem>();

                foreach (var path in await copy(DragCopies.NewFolder(kind)))
                {
                    items.Add(Directory.Exists(path) ? await StorageFolder.GetFolderFromPathAsync(path) : await StorageFile.GetFileFromPathAsync(path));
                }

                request.SetData(items);
            }
            catch (Exception exception)
            {
                // Nothing above catches here: the drop stays empty instead of ending Fenpo.
                App.GetService<ILogger<FilesPage>>().LogWarning("A drop from the phone failed: {Reason}", exception.Message);
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    // To a device without Fenpo: a page on this PC that a QR code opens.
    private async void OnShareClick(object sender, RoutedEventArgs e) => await ShareAsync([]);

    /// <summary>
    /// Opens the window that shares files by QR code.
    /// </summary>
    /// <param name="files">What to offer at first.</param>
    /// <returns>A task that completes when sharing ended.</returns>
    public async Task ShareAsync(IReadOnlyList<string> files) => await new ShareDialog(files) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();

    private void OnPickClick(object sender, RoutedEventArgs e) => _ = PickAndSendAsync();

    private void OnPasteClick(object sender, RoutedEventArgs e) => _ = PasteAsync();

    private void OnPasteInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        // Text goes into the text box that has the focus.
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox)
        {
            return;
        }

        args.Handled = true;
        _ = PasteAsync();
    }

    // Files copied in File Explorer.
    private async Task PasteAsync()
    {
        try
        {
            var view = Clipboard.GetContent();
            var items = view.Contains(StandardDataFormats.StorageItems) ? await view.GetStorageItemsAsync() : [];

            if (items.Count == 0)
            {
                Files.SayNothingCopied();
                return;
            }

            // A folder is answered as one that was dropped.
            await Files.SendAsync([.. items.Select(i => i.Path).Where(p => p.Length > 0)]);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Another program holds the clipboard.
            Files.SayNothingCopied();
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        await Files.SendAsync([.. items.OfType<StorageFile>().Select(f => f.Path)]);
    }
}
