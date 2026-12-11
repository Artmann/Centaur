using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Centaur.Core.Hosting;

namespace Centaur.App;

// Owned directly by MainWindow, mirroring how TabManager itself sits outside the
// DI/extension system. When a change is written is SessionAutosave's call; this class connects
// it to the window, the tabs and a dispatcher timer, and turns the screen into SessionData.
public class SessionManager
{
    readonly Window window;
    readonly TabManager tabManager;
    readonly SessionStore store;
    readonly INotificationService notifications;
    readonly DispatcherTimer saveTimer;
    readonly SessionAutosave autosave;
    bool isRestoring = true;

    public SessionManager(
        Window window,
        TabManager tabManager,
        SessionStore store,
        INotificationService notifications
    )
    {
        this.window = window;
        this.tabManager = tabManager;
        this.store = store;
        this.notifications = notifications;

        saveTimer = new DispatcherTimer();
        autosave = new SessionAutosave(Capture, Write, () => DateTime.UtcNow, ScheduleTick);
        saveTimer.Tick += (_, _) =>
        {
            saveTimer.Stop();
            Guarded(autosave.Tick);
        };

        ApplyWindowBounds();

        window.Resized += (_, _) => OnChanged();
        window.PositionChanged += (_, _) => OnChanged();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty)
            {
                OnChanged();
            }
        };
        tabManager.LayoutChanged += OnChanged;
        tabManager.ShellExited += autosave.ShellExited;
    }

    void ApplyWindowBounds()
    {
        var data = store.Data;
        window.Width = data.WindowWidth;
        window.Height = data.WindowHeight;

        if (data.WindowX is int x && data.WindowY is int y)
        {
            var point = new PixelPoint(x, y);
            var fitsOnScreen = false;
            foreach (var screen in window.Screens.All)
            {
                if (screen.Bounds.Contains(point))
                {
                    fitsOnScreen = true;
                    break;
                }
            }
            if (fitsOnScreen)
            {
                window.Position = point;
            }
        }

        if (data.WindowMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    // Called from MainWindow.Loaded, after the ExtensionHost has activated.
    public void RestoreTabsOrCreateInitial()
    {
        var data = store.Data;
        if (data.Tabs.Count == 0)
        {
            tabManager.CreateTab();
            isRestoring = false;
            return;
        }

        try
        {
            RestoreTabs(data);
        }
        catch (Exception ex)
        {
            StartOverWithBlankTab(ex);
        }
        finally
        {
            isRestoring = false;
        }
    }

    void RestoreTabs(SessionData data)
    {
        foreach (var sessionTab in data.Tabs)
        {
            var cwd = SessionSnapshot.FirstLeafWorkingDirectory(sessionTab.Root);
            var tab = tabManager.CreateTab(sessionTab.Title, cwd);
            SessionSnapshot.RestoreInto(sessionTab.Root, tab.Panes.FocusedLeaf, tab.Panes);
        }

        if (data.ActiveTabIndex >= 0 && data.ActiveTabIndex < tabManager.Tabs.Count)
        {
            tabManager.ActivateTab(tabManager.Tabs[data.ActiveTabIndex].Id);
        }
    }

    /// <summary>Replaces whatever partially restored. The fallback tab is created first so
    /// TabManager never sees a zero-tab state, which would close the window.</summary>
    void StartOverWithBlankTab(Exception ex)
    {
        // The file is about to be overwritten by the blank tab, so keep what could not be
        // restored where the user can find it.
        var copy = store.KeepCopy("unrestorable");
        var kept = copy == null ? "" : $" The saved layout was kept at {copy}.";

        var broken = tabManager.Tabs.ToArray();
        tabManager.CreateTab();
        foreach (var tab in broken)
        {
            tabManager.CloseTab(tab.Id);
        }

        notifications.Show(
            "Session Restore Error",
            $"Your saved tabs and panes couldn't be restored ({ex.Message}). Starting with a blank tab instead.{kept}",
            NotificationSeverity.Warning
        );
    }

    void OnChanged()
    {
        if (!isRestoring)
        {
            autosave.Changed();
        }
    }

    void ScheduleTick(TimeSpan delay)
    {
        saveTimer.Stop();
        saveTimer.Interval = delay;
        saveTimer.Start();
    }

    /// <summary>Reading the panes back can throw; a failed save must not take the app down
    /// with it, or go unreported.</summary>
    void Guarded(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex)
        {
            notifications.Show(
                "Session Save Failed",
                $"Could not save your current tabs and panes: {ex.Message}. They will be saved "
                    + "again at the next change; if this keeps happening, restart Centaur.",
                NotificationSeverity.Warning
            );
        }
    }

    void Write(SessionData data)
    {
        store.Data = data;
        store.Save();
    }

    SessionData Capture()
    {
        var tabs = new List<SessionTab>();
        var activeIndex = 0;
        for (var i = 0; i < tabManager.Tabs.Count; i++)
        {
            var tab = tabManager.Tabs[i];
            if (tab.Id == tabManager.ActiveTabId)
            {
                activeIndex = i;
            }
            tabs.Add(
                new SessionTab { Title = tab.Title, Root = SessionSnapshot.Capture(tab.Panes.Root) }
            );
        }

        var isNormal = window.WindowState == WindowState.Normal;
        var previous = store.Data;
        return new SessionData
        {
            Tabs = tabs,
            ActiveTabIndex = activeIndex,
            WindowX = isNormal ? window.Position.X : previous.WindowX,
            WindowY = isNormal ? window.Position.Y : previous.WindowY,
            WindowWidth = isNormal ? window.Width : previous.WindowWidth,
            WindowHeight = isNormal ? window.Height : previous.WindowHeight,
            WindowMaximized = window.WindowState == WindowState.Maximized,
        };
    }

    /// <summary>Called from MainWindow.Closed: writes what is pending, then ignores the
    /// teardown that follows.</summary>
    public void WindowClosed()
    {
        saveTimer.Stop();
        Guarded(autosave.WindowClosed);
    }

    /// <summary>Windows is about to end the session; the shells are still alive.</summary>
    public void SessionEnding()
    {
        saveTimer.Stop();
        Guarded(autosave.SessionEnding);
    }

    public void SessionEndCancelled() => autosave.SessionEndCancelled();
}
