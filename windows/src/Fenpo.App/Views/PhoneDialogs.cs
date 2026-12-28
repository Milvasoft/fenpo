using Fenpo.App.Services;
using Fenpo.Bluetooth;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Views;

/// <summary>
/// Questions about the iPhone's pairing that both the pairing wizard and the settings ask.
/// </summary>
internal static class PhoneDialogs
{
    /// <summary>
    /// Repairs a broken pairing: says what the user has to remove on the iPhone, removes the pairing here and opens the
    /// wizard to pair again.
    /// </summary>
    /// <param name="owner">Element the question belongs to.</param>
    /// <returns>A task that completes when the pairing is removed or the user changed their mind.</returns>
    public static async Task RepairAsync(FrameworkElement owner)
    {
        var localization = App.GetService<LocalizationService>();
        var dialog = Create(owner, localization.GetString("Repair_Title"), localization.GetString("Repair_Text"), localization.GetString("Repair_Confirm"));

        if (await ShowAsync(dialog))
        {
            await App.GetService<BluetoothHostedService>().ForgetIphoneAsync();
            App.GetService<MainWindow>().ShowPairing();
        }
    }

    /// <summary>
    /// Lets the user pick the iPhone among the phones paired in Windows.
    /// </summary>
    /// <param name="owner">Element the question belongs to.</param>
    /// <returns>A task that completes when the user picked or changed their mind.</returns>
    public static async Task ChooseAsync(FrameworkElement owner)
    {
        var bluetooth = App.GetService<BluetoothHostedService>();
        var phones = bluetooth.Choices;

        if (phones.Count == 0)
        {
            return;
        }

        var localization = App.GetService<LocalizationService>();
        var list = new RadioButtons { Header = localization.GetString("Choose_Text") };

        foreach (var phone in phones)
        {
            list.Items.Add(phone.Name);
        }

        list.SelectedIndex = Math.Max(0, phones.ToList().FindIndex(p => p.LeDeviceId == bluetooth.Phone?.LeDeviceId));
        var dialog = Create(owner, localization.GetString("Choose_Title"), list, localization.GetString("Choose_Confirm"));

        if (await ShowAsync(dialog) && list.SelectedIndex >= 0)
        {
            bluetooth.UseIphone(phones[list.SelectedIndex].LeDeviceId);
        }
    }

    private static ContentDialog Create(FrameworkElement owner, string title, object content, string confirm) => new()
    {
        XamlRoot = owner.XamlRoot,
        Title = title,
        Content = content,
        PrimaryButtonText = confirm,
        CloseButtonText = App.GetService<LocalizationService>().GetString("Forget_Cancel"),
        DefaultButton = ContentDialogButton.Primary,
        RequestedTheme = owner.ActualTheme,
    };

    private static async Task<bool> ShowAsync(ContentDialog dialog)
    {
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // Another dialog is open or the window is gone.
            return false;
        }
    }
}
