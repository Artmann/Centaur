using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Centaur.Rendering;

namespace Centaur.App;

/// <summary>
/// Drives a control's redraws off the compositor's vsync: the pane marks itself dirty from
/// wherever the change happened - including the PTY read thread - and at most one repaint
/// follows per frame.
///
/// The loop is only alive while the control is in the visual tree. Detaching pauses it rather
/// than tearing anything down, so a pane survives being re-parented into a split.
/// </summary>
public sealed class PaneFrameLoop
{
    readonly Control owner;
    readonly FrameScheduler scheduler = new();

    // Overlays that animate on their own clock (FPS counter, profiler) need frames even when
    // nothing in the terminal changed.
    readonly Func<bool> overlaysSelfUpdating;

    // Blinking cells are the one thing that needs a repaint on wall-clock time rather than on
    // terminal output, so the loop owns the phase and asks whether anything is blinking.
    readonly Func<bool> blinkingCellsPresent;

    public PaneFrameLoop(
        Control owner,
        Func<bool> overlaysSelfUpdating,
        Func<bool> blinkingCellsPresent
    )
    {
        this.owner = owner;
        this.overlaysSelfUpdating = overlaysSelfUpdating;
        this.blinkingCellsPresent = blinkingCellsPresent;
    }

    /// <summary>The SGR 5/6 blink half-cycle the next frame should be drawn in.</summary>
    public BlinkPhase Blink { get; } = new();

    /// <summary>True while the loop is running, i.e. the pane is on screen.</summary>
    public bool Running { get; private set; }

    public void Start()
    {
        Running = true;
        scheduler.Disarm();
        MarkDirty();
    }

    public void Stop()
    {
        Running = false;
    }

    /// <summary>"Something visible changed; repaint on the next vsync." Safe from any thread.
    /// An idle pane requests no frames, so the first mark after a quiet spell wakes the loop -
    /// through the dispatcher when it comes from the PTY read thread.</summary>
    public void MarkDirty()
    {
        if (!scheduler.MarkDirty())
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Schedule();
        }
        else
        {
            Dispatcher.UIThread.Post(Schedule, DispatcherPriority.Render);
        }
    }

    void Schedule()
    {
        var topLevel = Running ? TopLevel.GetTopLevel(owner) : null;
        if (topLevel is null)
        {
            // No frame will come, so let the next mark (Start re-marks) ask again.
            scheduler.Disarm();
            return;
        }

        topLevel.RequestAnimationFrame(OnFrame);
    }

    void OnFrame(TimeSpan timestamp)
    {
        if (!Running)
        {
            scheduler.Disarm();
            return;
        }

        // Advance the blink phase, but only force a repaint when the last frame actually
        // contained blinking cells - an ordinary terminal must still idle at zero frames.
        var blinking = blinkingCellsPresent();
        var overlays = overlaysSelfUpdating();
        var repaint = Blink.Advance(timestamp) && blinking;

        if (scheduler.Tick(Stopwatch.GetTimestamp(), overlays) || repaint)
        {
            owner.InvalidateVisual();
        }

        // Nothing animating: park, and let the next MarkDirty wake the loop. The UI thread
        // then does no work at all between keystrokes.
        if (scheduler.KeepTicking(blinking || overlays))
        {
            Schedule();
        }
    }
}
