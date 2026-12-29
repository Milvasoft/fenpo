namespace Fenpo.Core.Channel;

/// <summary>
/// Runs asynchronous work one piece after another, in the order it was handed over, however long each takes.
/// </summary>
public sealed class InOrder
{
    private readonly Lock _lock = new();
    private Task _last = Task.CompletedTask;

    /// <summary>
    /// Queues work and returns at once.
    /// </summary>
    /// <param name="work">Starts when everything handed over before it has ended, also when that failed.</param>
    /// <returns>A task that ends with the work.</returns>
    public Task Run(Func<Task> work)
    {
        lock (_lock)
        {
            return _last = AfterAsync(_last, work);
        }
    }

    private static async Task AfterAsync(Task previous, Func<Task> work)
    {
        // Yielding keeps the work off the caller's thread and out of the lock.
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        await work();
    }
}
