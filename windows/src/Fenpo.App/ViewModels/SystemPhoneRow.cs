using CommunityToolkit.Mvvm.ComponentModel;
using Fenpo.Core.Settings;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A phone that can be allowed to use the lock screen and Windows' question for administrator rights.
/// </summary>
/// <param name="id">Its id.</param>
/// <param name="name">Its name.</param>
/// <param name="settings">Settings.</param>
public sealed partial class SystemPhoneRow(string id, string name, ISettingsStore settings) : ObservableObject
{
    private readonly ISettingsStore _settings = settings;
    private bool _following;

    /// <summary>Gets its id.</summary>
    public string Id { get; } = id;

    /// <summary>Gets its name.</summary>
    public string Name { get; } = name;

    /// <summary>Gets or sets a value indicating whether it is allowed.</summary>
    [ObservableProperty]
    public partial bool IsAllowed { get; set; }

    /// <summary>
    /// Shows what the settings say.
    /// </summary>
    /// <param name="settings">Settings.</param>
    public void Follow(AppSettings settings)
    {
        _following = true;
        IsAllowed = settings.SystemWindowsPhones.Contains(Id);
        _following = false;
    }

    partial void OnIsAllowedChanged(bool value)
    {
        if (!_following)
        {
            _settings.Update(s => s with { SystemWindowsPhones = [.. s.SystemWindowsPhones.Where(p => p != Id), .. value ? [Id] : Array.Empty<string>()] });
        }
    }
}
