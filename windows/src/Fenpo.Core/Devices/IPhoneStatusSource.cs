namespace Fenpo.Core.Devices;

/// <summary>
/// Publishes the phone's status as it changes.
/// </summary>
public interface IPhoneStatusSource
{
    /// <summary>
    /// Raised after <see cref="Current"/> changed.
    /// </summary>
    event EventHandler<PhoneStatus>? Changed;

    /// <summary>
    /// Raised when another phone is shown.
    /// </summary>
    event EventHandler<PhoneKind>? ActiveChanged;

    /// <summary>
    /// Gets the status of the phone whose details are shown. The others work all the same.
    /// </summary>
    PhoneStatus Current { get; }

    /// <summary>
    /// Gets which kind of phone is shown.
    /// </summary>
    PhoneKind Active { get; }

    /// <summary>
    /// Gets the status of each phone, shown or not.
    /// </summary>
    /// <param name="kind">Phone.</param>
    /// <returns>Its latest status.</returns>
    PhoneStatus StatusOf(PhoneKind kind);

    /// <summary>
    /// Shows a phone and remembers the choice.
    /// </summary>
    /// <param name="kind">Phone.</param>
    void Use(PhoneKind kind);
}
