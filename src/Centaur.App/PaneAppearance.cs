using System.Runtime.InteropServices;
using Avalonia.Threading;
using Centaur.Core.Terminal;
using Centaur.Rendering;

namespace Centaur.App;

/// <summary>
/// A pane's half of the settings: the renderer it draws with, rebuilt whenever an appearance
/// setting moves, plus the two settings that are behaviour rather than layout - how much
/// scrollback to keep, and what a BEL should do.
///
/// The renderer captures the theme and the cell metrics when it is constructed, and the whole
/// grid is laid out on those metrics, so a font or theme change means a new renderer and a
/// re-measure rather than a mutation.
/// </summary>
sealed class PaneAppearance : IDisposable
{
    readonly TerminalServices services;
    readonly TerminalSurface surface;
    readonly Action markDirty;
    readonly Action reMeasure;
    readonly DispatcherTimer flashTimer;

    // Held so they can be unsubscribed; both are on objects that outlive the pane.
    readonly Action<string> settingsChanged;
    readonly Action bellRang;

    // The renderer the last settings change replaced. A frame already handed to the
    // compositor may still draw with it; its lock makes that safe, but a disposed renderer
    // draws nothing, so it is kept for one more change rather than blanking that frame.
    // Older ones are disposed: each holds Skia resources and a font-fallback thread, and
    // stepping the font size retires one per click.
    TerminalRenderer? retired;

    public PaneAppearance(
        TerminalServices services,
        TerminalSurface surface,
        TerminalRenderer renderer,
        Action markDirty,
        Action reMeasure
    )
    {
        this.services = services;
        this.surface = surface;
        this.markDirty = markDirty;
        this.reMeasure = reMeasure;
        Renderer = renderer;
        renderer.BlinkingStarted += markDirty;

        flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        flashTimer.Tick += (_, _) => EndFlash();

        settingsChanged = OnSettingsChanged;
        bellRang = OnBell;
        services.Settings.Changed += settingsChanged;
        surface.Parser.Bell += bellRang;
    }

    /// <summary>The renderer the next frame should be drawn with.</summary>
    public TerminalRenderer Renderer { get; private set; }

    /// <summary>True while a visual bell is washing the pane.</summary>
    public bool BellFlashing { get; private set; }

    void OnSettingsChanged(string id)
    {
        // A save can come from anywhere - the settings page is on the UI thread, but the
        // working-directory tracker saves from wherever the command was noticed.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSettingsChanged(id));
            return;
        }

        if (id is SettingIds.Scrollback or "")
        {
            surface.SetScrollbackLines(services.Settings.ScrollbackLines);
        }

        if (SettingIds.AffectsRendering(id))
        {
            Rebuild();
        }
    }

    void Rebuild()
    {
        var theme = services.Theme;

        retired?.Dispose();
        retired = Renderer;
        Renderer = new TerminalRenderer(
            theme,
            TerminalAppearance.From(services.Settings),
            services.Profiler
        );
        Renderer.BlinkingStarted += markDirty;

        surface.UseRenderer(Renderer);
        surface.SetTheme(theme);

        // The cell size may have moved, and the grid is sized in cells, so the pane has to
        // re-measure before the new renderer draws anything.
        reMeasure();
        markDirty();
    }

    // Raised from the pty read thread, for every BEL the program emits.
    void OnBell() => Dispatcher.UIThread.Post(Ring);

    void Ring()
    {
        switch (services.Settings.Bell)
        {
            case BellMode.Sound:
                // MessageBeep rather than Console.Beep, which synthesises a tone synchronously
                // and would stall the UI thread for the length of it.
                _ = MessageBeep(messageBeepDefault);
                break;
            case BellMode.Flash:
                BellFlashing = true;
                flashTimer.Stop();
                flashTimer.Start();
                markDirty();
                break;
        }
    }

    void EndFlash()
    {
        flashTimer.Stop();
        BellFlashing = false;
        markDirty();
    }

    public void Dispose()
    {
        services.Settings.Changed -= settingsChanged;
        surface.Parser.Bell -= bellRang;
        flashTimer.Stop();

        retired?.Dispose();
        retired = null;
        Renderer.Dispose();
    }

    // MB_OK - the system's default notification sound.
    const uint messageBeepDefault = 0x00000000;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool MessageBeep(uint type);
}
