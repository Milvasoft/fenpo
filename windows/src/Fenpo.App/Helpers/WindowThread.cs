using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;

namespace Fenpo.App.Helpers;

/// <summary>
/// Work for the window's thread. An exception leaving a queued piece of work ends the program at once and past every
/// handler; here it is logged, and only that piece is lost.
/// </summary>
internal static class WindowThread
{
    /// <summary>
    /// Queues work.
    /// </summary>
    /// <param name="queue">The window's queue.</param>
    /// <param name="work">Work.</param>
    /// <returns>False when the queue takes nothing any more.</returns>
    public static bool Post(this DispatcherQueue queue, Action work) => queue.TryEnqueue(() =>
    {
        try
        {
            work();
        }
        catch (Exception exception)
        {
            Note(exception);
        }
    });

    /// <summary>
    /// Queues work that goes on after its first wait.
    /// </summary>
    /// <param name="queue">The window's queue.</param>
    /// <param name="work">Work.</param>
    /// <returns>False when the queue takes nothing any more.</returns>
    public static bool Post(this DispatcherQueue queue, Func<Task> work) => queue.TryEnqueue(async () =>
    {
        try
        {
            await work();
        }
        catch (Exception exception)
        {
            Note(exception);
        }
    });

    /// <summary>
    /// Runs work every time a timer is due.
    /// </summary>
    /// <param name="timer">Timer of the window's thread.</param>
    /// <param name="work">Work.</param>
    public static void OnTick(this DispatcherQueueTimer timer, Action work) => timer.Tick += (_, _) =>
    {
        try
        {
            work();
        }
        catch (Exception exception)
        {
            Note(exception);
        }
    };

    private static void Note(Exception exception) => App.GetService<ILogger<App>>().LogError(exception, "Work on the window's thread failed");

    /// <summary>
    /// Brings awaiting code back to the window's thread, with the same care: what an <c>async void</c> handler throws
    /// comes through here.
    /// </summary>
    /// <param name="queue">The window's queue.</param>
    internal sealed class Context(DispatcherQueue queue) : SynchronizationContext
    {
        private readonly DispatcherQueue _queue = queue;

        /// <inheritdoc/>
        public override void Post(SendOrPostCallback d, object? state) => _queue.Post(() => d(state));

        /// <inheritdoc/>
        public override SynchronizationContext CreateCopy() => new Context(_queue);
    }
}
