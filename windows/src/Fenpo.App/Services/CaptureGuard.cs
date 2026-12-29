using Fenpo.App.Helpers;
using Fenpo.Core.Settings;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Fenpo.App.Services;

/// <summary>
/// Leaves Fenpo's windows out of screen sharing, recordings and screenshots while the user wants that. Windows
/// notifications are not Fenpo's windows; hiding their text is a setting of its own.
/// </summary>
/// <param name="settings">Settings.</param>
public sealed class CaptureGuard(ISettingsStore settings)
{
    private readonly ISettingsStore _settings = settings;

    /// <summary>
    /// Follows the setting for a window until it closes. Call on the window's thread.
    /// </summary>
    /// <param name="window">A Fenpo window.</param>
    public void Register(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var hidden = false;

        void Apply(AppSettings current)
        {
            if (current.HideFromCapture != hidden)
            {
                hidden = current.HideFromCapture;
                NativeMethods.HideFromCapture(hwnd, hidden);
            }
        }

        void OnChanged(object? sender, AppSettings current) => window.DispatcherQueue.Post(() => Apply(current));

        Apply(_settings.Current);
        _settings.Changed += OnChanged;
        window.Closed += (_, _) => _settings.Changed -= OnChanged;
    }
}
