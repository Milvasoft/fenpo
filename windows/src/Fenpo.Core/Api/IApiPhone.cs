namespace Fenpo.Core.Api;

/// <summary>
/// What the local API can ask Fenpo on the phone for.
/// </summary>
public interface IApiPhone
{
    /// <summary>
    /// Puts text on the phone's clipboard.
    /// </summary>
    /// <param name="text">Text.</param>
    /// <returns>Null when the phone's app is not connected or does not do this; false when it could not be sent.</returns>
    Task<bool?> SendTextAsync(string text);

    /// <summary>
    /// Makes the phone ring.
    /// </summary>
    /// <returns>See <see cref="SendTextAsync"/>.</returns>
    Task<bool?> RingAsync();

    /// <summary>
    /// Shows a notification on the phone.
    /// </summary>
    /// <param name="title">Title.</param>
    /// <param name="text">Text; may be empty.</param>
    /// <returns>See <see cref="SendTextAsync"/>.</returns>
    Task<bool?> NotifyAsync(string title, string text);
}
