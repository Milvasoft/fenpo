namespace Fenpo.Core.Settings;

/// <summary>
/// What a paired phone may do with this PC. One permission for the user, two settings underneath.
/// </summary>
public enum PhoneControl
{
    /// <summary>Nothing.</summary>
    Off = -1,

    /// <summary>It sees the screen, and moves the pointer and types.</summary>
    SeeAndUse = 0,

    /// <summary>It only sees the screen.</summary>
    WatchOnly = 1,

    /// <summary>It is a touchpad and keyboard, without a picture.</summary>
    InputOnly = 2,
}

/// <summary>
/// Reads and writes <see cref="PhoneControl"/>.
/// </summary>
public static class PhoneControlSettings
{
    /// <summary>
    /// Says what the phone may do.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <returns>What it may do.</returns>
    public static PhoneControl OfPhone(this AppSettings settings) => (settings.PcScreenOnPhone, settings.PcInputEnabled) switch
    {
        (true, true) => PhoneControl.SeeAndUse,
        (true, false) => PhoneControl.WatchOnly,
        (false, true) => PhoneControl.InputOnly,
        _ => PhoneControl.Off,
    };

    /// <summary>
    /// Changes what the phone may do.
    /// </summary>
    /// <param name="settings">Settings.</param>
    /// <param name="control">What it may do.</param>
    /// <returns>The changed settings.</returns>
    public static AppSettings WithPhone(this AppSettings settings, PhoneControl control) => settings with
    {
        PcScreenOnPhone = control is PhoneControl.SeeAndUse or PhoneControl.WatchOnly,
        PcInputEnabled = control is PhoneControl.SeeAndUse or PhoneControl.InputOnly,
    };
}
