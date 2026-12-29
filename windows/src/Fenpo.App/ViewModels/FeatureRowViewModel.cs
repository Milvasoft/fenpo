using Fenpo.App.Services;
using Fenpo.Core.Devices;
using Fenpo.Core.Network;
using Fenpo.Core.Pairing;

namespace Fenpo.App.ViewModels;

/// <summary>
/// A feature in the list after pairing: works, needs a step, needs the app, or not possible.
/// </summary>
/// <param name="Name">Name.</param>
/// <param name="Text">What it needs, or that it works.</param>
/// <param name="State">Colour of its mark.</param>
public sealed record FeatureRowViewModel(string Name, string Text, CheckState State)
{
    /// <summary>
    /// Creates the row for a feature.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <param name="feature">Feature.</param>
    /// <param name="state">Its state.</param>
    /// <param name="localization">Texts.</param>
    /// <returns>The row.</returns>
    public static FeatureRowViewModel Of(PhoneKind kind, PhoneFeature feature, FeatureState state, LocalizationService localization)
    {
        var text = state == FeatureState.NeedsStep
            ? localization.GetString($"FeatureStep_{kind}_{(feature == PhoneFeature.Messages ? "Messages" : feature == PhoneFeature.Media && kind == PhoneKind.Android ? "Media" : "Notifications")}")
            : localization.GetString($"FeatureState_{state}");
        return new(localization.GetString($"Feature_{feature}"), text, state switch
        {
            FeatureState.Works => CheckState.Good,
            FeatureState.NeedsStep => CheckState.Warning,
            _ => CheckState.Neutral,
        });
    }
}
