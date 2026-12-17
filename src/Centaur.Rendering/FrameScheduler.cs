using System.Diagnostics;

namespace Centaur.Rendering;

/// <summary>
/// Drives the per-vsync render decision: when nothing has changed, skip the redraw. A
/// `MarkDirty()` call from any visual-state mutation queues exactly one render on the next
/// tick; an optional 500ms heartbeat keeps self-updating overlays (the FPS counter and the
/// profiler panel) alive even on an otherwise idle terminal.
///
/// An idle pane asks for no frames at all: the loop parks once nothing is dirty or animating,
/// and the next `MarkDirty()` reports that a frame has to be requested to wake it. `armed` is
/// 1 while a frame callback is pending, so a burst of marks from the PTY read thread asks for
/// one frame, not one each. Both sides change it with full fences, so a mark landing while a
/// tick decides to park is never lost.
/// </summary>
public sealed class FrameScheduler
{
    readonly long heartbeatTicks;
    long lastHeartbeatTimestamp;
    volatile bool dirty;
    int armed;

    public FrameScheduler(double frequency = 0)
    {
        var hz = frequency > 0 ? frequency : Stopwatch.Frequency;
        heartbeatTicks = (long)(0.5 * hz);
        dirty = true; // first frame after construction always renders
    }

    /// <summary>
    /// Marks the next tick as needing a render. Safe to call from any thread. Returns true
    /// when no frame is pending, i.e. the caller has to request one.
    /// </summary>
    public bool MarkDirty()
    {
        dirty = true;
        return Arm();
    }

    /// <summary>
    /// Called at the end of a tick: when something animates on its own clock (blink, a
    /// self-updating overlay), returns true if the caller has to request the next frame.
    /// Otherwise the loop parks until the next <see cref="MarkDirty"/>.
    /// </summary>
    public bool KeepTicking(bool animating) => animating && Arm();

    /// <summary>Forgets a pending frame that will never arrive, e.g. the pane left the tree.</summary>
    public void Disarm() => Interlocked.Exchange(ref armed, 0);

    bool Arm() => Interlocked.CompareExchange(ref armed, 1, 0) == 0;

    /// <summary>
    /// Called once per requested frame. When <paramref name="overlaysSelfUpdating"/> is true and the
    /// heartbeat interval has elapsed since the last render, this returns true to force a
    /// refresh of those overlays. Otherwise it returns true iff <see cref="MarkDirty"/> has
    /// been called since the last render.
    /// </summary>
    public bool Tick(long timestamp, bool overlaysSelfUpdating)
    {
        // The frame that was pending is this one. Disarm before reading the flag, with a full
        // fence, so a mark that misses this tick sees no pending frame and requests another.
        Disarm();

        if (overlaysSelfUpdating && timestamp - lastHeartbeatTimestamp >= heartbeatTicks)
        {
            dirty = true;
            lastHeartbeatTimestamp = timestamp;
        }

        if (dirty)
        {
            dirty = false;
            return true;
        }
        return false;
    }
}
