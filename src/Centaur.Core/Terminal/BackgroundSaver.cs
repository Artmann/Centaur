namespace Centaur.Core.Terminal;

/// <summary>
/// Runs a save on the thread pool instead of the caller's thread. A save flushes to the disk
/// itself, which takes milliseconds to tens of milliseconds - a dropped frame or two when the
/// caller is the UI thread.
///
/// Requests arriving while a save runs fold into one more save after it, so a burst costs at
/// most two writes and the last one always sees the latest state. The save must therefore read
/// its state when it runs, not when it was requested.
/// </summary>
public sealed class BackgroundSaver
{
    readonly Action save;
    readonly Action<Exception> onError;
    readonly object gate = new();

    Task running = Task.CompletedTask;
    bool pending;
    bool active;

    /// <param name="onError">Called on the pool thread with whatever a save threw.</param>
    public BackgroundSaver(Action save, Action<Exception> onError)
    {
        this.save = save;
        this.onError = onError;
    }

    /// <summary>Asks for a save and returns at once.</summary>
    public void Request()
    {
        lock (gate)
        {
            pending = true;
            if (active)
            {
                return;
            }

            active = true;
            running = Task.Run(drain);
        }
    }

    /// <summary>Blocks until every save requested so far has been written. For shutdown.</summary>
    public void Flush()
    {
        Task current;
        lock (gate)
        {
            current = running;
        }

        current.Wait();
    }

    void drain()
    {
        while (true)
        {
            lock (gate)
            {
                if (!pending)
                {
                    active = false;
                    return;
                }

                pending = false;
            }

            try
            {
                save();
            }
            catch (Exception ex)
            {
                onError(ex);
            }
        }
    }
}
