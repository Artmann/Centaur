namespace Centaur.App;

/// <summary>
/// Decides when the layout on screen may be written over the saved one.
/// </summary>
/// <remarks>
/// <para>Changes are debounced, so dragging a divider is one write rather than hundreds.</para>
/// <para>A pane that closes because its shell exited is not trusted straight away. When Windows
/// shuts down it kills the shells, each exit closes its pane, and the last one closes the
/// window: written as it happens, that is a saved session with nothing in it. So a layout that
/// lost panes to an exit is only written once the app has stayed up for
/// <see cref="ShellExitGrace"/> afterwards. If it dies or closes first, the file keeps the
/// layout from before the exit. Closing the window with a shell still running is unaffected,
/// and typing <c>exit</c> into the last pane brings that pane back next time, just as closing
/// the window would have.</para>
/// <para>Once the window has closed, or Windows has said the session is ending, the file is
/// frozen: whatever the teardown does to the panes after that is never written.</para>
/// </remarks>
public sealed class SessionAutosave
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan ShellExitGrace = TimeSpan.FromSeconds(5);

    readonly Func<SessionData> capture;
    readonly Action<SessionData> write;
    readonly Func<DateTime> clock;
    readonly Action<TimeSpan> scheduleTick;

    bool dirty;
    bool frozen;
    DateTime heldUntil = DateTime.MinValue;

    /// <param name="capture">Reads the layout currently on screen.</param>
    /// <param name="write">Persists a captured layout.</param>
    /// <param name="clock">The current time; tests pass their own.</param>
    /// <param name="scheduleTick">Asks for <see cref="Tick"/> to be called after the given
    /// delay, replacing any tick already asked for.</param>
    public SessionAutosave(
        Func<SessionData> capture,
        Action<SessionData> write,
        Func<DateTime> clock,
        Action<TimeSpan> scheduleTick
    )
    {
        this.capture = capture;
        this.write = write;
        this.clock = clock;
        this.scheduleTick = scheduleTick;
    }

    /// <summary>Something that is saved changed: tabs, panes, folders, titles or the window.</summary>
    public void Changed()
    {
        dirty = true;
        if (!frozen)
        {
            scheduleTick(Debounce);
        }
    }

    /// <summary>A pane is about to close because its shell exited rather than because the user
    /// closed it. Call this before the pane is removed.</summary>
    public void ShellExited() => heldUntil = clock() + ShellExitGrace;

    /// <summary>The timer asked for through <c>scheduleTick</c> has fired.</summary>
    public void Tick()
    {
        if (!dirty || frozen)
        {
            return;
        }

        var held = heldUntil - clock();
        if (held > TimeSpan.Zero)
        {
            scheduleTick(held);
            return;
        }

        WriteNow();
    }

    /// <summary>The window has closed. Writes what is pending, then stops for good.</summary>
    public void WindowClosed() => WriteAndFreeze();

    /// <summary>Windows asked whether the session may end (shutdown, restart or sign-out).
    /// Writes what is pending while every shell is still alive, then stops, because what follows
    /// is the shells being killed.</summary>
    public void SessionEnding() => WriteAndFreeze();

    /// <summary>Something vetoed the shutdown, so the session carries on.</summary>
    public void SessionEndCancelled()
    {
        frozen = false;
        if (dirty)
        {
            scheduleTick(Debounce);
        }
    }

    void WriteAndFreeze()
    {
        if (dirty && !frozen && clock() >= heldUntil)
        {
            WriteNow();
        }
        frozen = true;
    }

    void WriteNow()
    {
        dirty = false;
        write(capture());
    }
}
