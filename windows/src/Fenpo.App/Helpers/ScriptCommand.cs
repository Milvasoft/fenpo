using Fenpo.Sdk;

namespace Fenpo.App.Helpers;

/// <summary>
/// "fenpo notify" for scripts: asks the running Fenpo and ends without opening a window.
/// </summary>
internal static class ScriptCommand
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Runs the command in the arguments, if there is one.
    /// </summary>
    /// <param name="arguments">Command line without the program.</param>
    /// <returns>The exit code: 0 sent, 1 not sent, 2 wrong use; null when Fenpo should start as usual.</returns>
    public static int? Run(IReadOnlyList<string> arguments) => arguments.Count == 0 || !arguments[0].Equals("notify", StringComparison.OrdinalIgnoreCase)
        ? null
        : arguments.Count is 2 or 3 && !string.IsNullOrWhiteSpace(arguments[1])
            ? Task.Run(() => NotifyAsync(arguments[1], arguments.Count == 3 ? arguments[2] : string.Empty)).GetAwaiter().GetResult()
            : 2;

    private static async Task<int> NotifyAsync(string title, string text)
    {
        using var limit = new CancellationTokenSource(_limit);

        try
        {
            await using var client = await FenpoClient.ConnectAsync(TimeSpan.FromSeconds(3), cancellationToken: limit.Token);
            await client.NotifyPhoneAsync(title, text, limit.Token);
            return 0;
        }
        catch (Exception exception) when (exception is FenpoException or IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return 1;
        }
    }
}
