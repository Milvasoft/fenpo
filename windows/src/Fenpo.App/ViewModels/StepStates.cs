using Fenpo.Core.Pairing;

namespace Fenpo.App.ViewModels;

/// <summary>
/// The pairing model's step states as the wizard's circles show them. The circles know three; a step that is only
/// offered looks like one still ahead, so nothing seems to be waited for once the phone is connected.
/// </summary>
internal static class StepStates
{
    /// <summary>
    /// Gets the circle for a step.
    /// </summary>
    /// <param name="state">State from <see cref="PairingSteps"/>.</param>
    /// <returns>What the circle shows.</returns>
    public static StepState Of(PairingStepState state) => state switch
    {
        PairingStepState.Done => StepState.Done,
        PairingStepState.Current => StepState.Current,
        _ => StepState.Pending,
    };
}
