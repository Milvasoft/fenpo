using Fenpo.App.Services;
using Fenpo.Protocol.V1;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// Shows the page the phone has open and opens it here.
/// </summary>
internal static class OpenPageDialog
{
    /// <summary>
    /// Asks the phone, then its user here.
    /// </summary>
    /// <param name="owner">Element the dialog belongs to.</param>
    /// <returns>A task that completes when the dialog is closed.</returns>
    public static async Task ShowAsync(FrameworkElement owner)
    {
        var pages = App.GetService<OpenPageService>();
        var item = pages.PhoneTells ? await pages.AskAsync() : null;
        var found = item is { State: OpenItemState.Found };
        var dialog = Create(owner, item, pages.PhoneTells);

        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && found)
            {
                pages.Open(item!);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // Another dialog is open or the window is gone.
        }
    }

    /// <summary>
    /// Builds the dialog.
    /// </summary>
    /// <param name="owner">Element it belongs to.</param>
    /// <param name="item">The phone's answer; null when there is none.</param>
    /// <param name="tells">Whether the phone can say what it has open.</param>
    /// <returns>The dialog.</returns>
    public static ContentDialog Create(FrameworkElement owner, OpenItem? item, bool tells)
    {
        var localization = App.GetService<LocalizationService>();
        var found = item is { State: OpenItemState.Found };
        var content = new StackPanel { Spacing = 4, MinWidth = 320, MaxWidth = 440 };

        if (found)
        {
            var host = new Uri(item!.Url).Host;
            content.Children.Add(new TextBlock { Text = item.Title.Length > 0 ? item.Title : host, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
            content.Children.Add(Caption(item.App.Length > 0 ? $"{host} · {item.App}" : host));

            if (item.HasPositionMs && item.PositionMs >= 5000)
            {
                var at = TimeSpan.FromMilliseconds(item.PositionMs);
                content.Children.Add(Caption(localization.Format("OpenPage_At", at.TotalHours >= 1 ? at.ToString(@"h\:mm\:ss") : at.ToString(@"m\:ss"))));
            }
        }
        else
        {
            content.Children.Add(new TextBlock
            {
                Text = localization.GetString(!tells ? "OpenPage_Cannot" : item?.State switch
                {
                    OpenItemState.Private => "OpenPage_Private",
                    OpenItemState.NotAllowed => "OpenPage_NotAllowed",
                    OpenItemState.Nothing => "OpenPage_Nothing",
                    _ => "OpenPage_NoAnswer",
                }),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot,
            Title = localization.GetString("OpenPage_Title"),
            Content = content,
            CloseButtonText = localization.GetString(found ? "Forget_Cancel" : "OpenPage_Close"),
            DefaultButton = found ? ContentDialogButton.Primary : ContentDialogButton.Close,
            RequestedTheme = owner.ActualTheme,
        };

        if (found)
        {
            dialog.PrimaryButtonText = localization.GetString("OpenPage_Open");
        }

        return dialog;
    }

    private static TextBlock Caption(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["FenpoCaptionTextStyle"], TextWrapping = TextWrapping.Wrap };
}
