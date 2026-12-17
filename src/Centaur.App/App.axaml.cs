using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Centaur.App.Menus;
using Centaur.App.Menus.Providers;
using Centaur.Core.Diagnostics;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Centaur.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Centaur.App;

public partial class App : Application
{
    public static ServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        PublishChromeBrushes();
    }

    /// <summary>
    /// Puts <see cref="ChromeTheme"/>'s brushes where XAML can reach them. They are published
    /// once and mutated in place afterwards, so the window styles bind to the live brush and a
    /// theme change repaints without reloading a dictionary.
    /// </summary>
    void PublishChromeBrushes()
    {
        Resources["chromeBase"] = ChromeTheme.Base;
        Resources["chromeSurface"] = ChromeTheme.Surface;
        Resources["chromeSurfaceHover"] = ChromeTheme.SurfaceHover;
        Resources["chromeBorder"] = ChromeTheme.Border;
        Resources["chromeForeground"] = ChromeTheme.Foreground;
        Resources["chromeDim"] = ChromeTheme.Dim;
        Resources["chromeAccent"] = ChromeTheme.Accent;
        Resources["chromeDanger"] = ChromeTheme.Danger;
        Resources["chromeDangerPressed"] = ChromeTheme.DangerPressed;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();
        Services.GetRequiredService<Settings>().Load();
        var sessionWarning = Services.GetRequiredService<SessionStore>().Load();
        if (sessionWarning != null)
        {
            // Queued until the window exists to show it.
            Services
                .GetRequiredService<INotificationService>()
                .Show(
                    "Problem reading your saved tabs",
                    sessionWarning,
                    NotificationSeverity.Warning
                );
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(
                Services.GetRequiredService<TerminalServices>(),
                Services.GetRequiredService<NotificationServiceExtension>(),
                Services.GetRequiredService<SessionStore>()
            );
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Builds the application's service graph. Internal so the tests can resolve it
    /// without starting a window.</summary>
    internal static void ConfigureServices(IServiceCollection services)
    {
        AddHosting(services);
        AddOverlays(services);
        AddHistory(services);
        AddContextMenu(services);
        AddSettings(services);
        AddUpdates(services);

        // The bundle every terminal pane is constructed with.
        services.AddSingleton(sp =>
        {
            var terminalServices = new TerminalServices
            {
                Host = sp.GetRequiredService<ExtensionHost>(),
                Notifications = sp.GetRequiredService<INotificationService>(),
                CommandHistory = sp.GetRequiredService<CommandHistory>(),
                ReverseSearch = sp.GetRequiredService<ReverseSearchState>(),
                Settings = sp.GetRequiredService<Settings>(),
                Profiler = sp.GetRequiredService<RenderProfiler>(),
                FpsOverlay = sp.GetRequiredService<FpsOverlayExtension>(),
                HistoryLocks = HistoryLockWarnings.Create(
                    sp.GetRequiredService<INotificationService>()
                ),
            };

            // Subscribed here, before the window and the panes exist, so the cached theme is
            // already invalidated by the time their own handlers read it back.
            terminalServices.WatchSettings();
            return terminalServices;
        });

        // Session (tabs/panes/window layout persistence)
        services.AddSingleton(sp =>
        {
            var path = AppDataPath("session.json");
            return new SessionStore(path, StorageErrorReporter(sp, "session layout", path));
        });
    }

    static void AddHosting(IServiceCollection services)
    {
        services.AddSingleton<ExtensionHost>();

        // Registered under IProvider as well, not just IThemeProvider: the host is built from
        // IEnumerable<IProvider>, and a registration for a derived interface does not satisfy
        // that. Without this line the host has no theme provider, so the settings page's theme
        // picker has nothing to offer and every pane silently falls back to the built-in theme.
        services.AddSingleton<CatppuccinThemeProvider>();
        services.AddSingleton<IThemeProvider>(sp =>
            sp.GetRequiredService<CatppuccinThemeProvider>()
        );
        services.AddSingleton<IProvider>(sp => sp.GetRequiredService<CatppuccinThemeProvider>());
        services.AddSingleton<NotificationServiceExtension>();
        services.AddSingleton<IExtension>(sp =>
            sp.GetRequiredService<NotificationServiceExtension>()
        );
        services.AddSingleton<INotificationService>(sp =>
            sp.GetRequiredService<NotificationServiceExtension>()
        );

        // Registered right after notifications, ahead of the extensions it measures, so its
        // recorder is listening before any of them activates.
        services.AddSingleton<IExtension>(sp => new MetricsExtension(
            sp.GetRequiredService<INotificationService>(),
            new MetricsLog(AppDataPath("metrics"))
        ));
    }

    static void AddOverlays(IServiceCollection services)
    {
        services.AddSingleton<FpsOverlayExtension>();
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<FpsOverlayExtension>());
        services.AddSingleton<RenderProfiler>();
        services.AddSingleton<ProfilerOverlayExtension>();
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<ProfilerOverlayExtension>());
    }

    /// <summary>Shared command history, and the two features that read from it.</summary>
    static void AddHistory(IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var path = AppDataPath("command-history.json");
            return new CommandHistory(path, StorageErrorReporter(sp, "command history", path));
        });

        services.AddSingleton<SuggestionExtension>();
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<SuggestionExtension>());

        services.AddSingleton<ReverseSearchState>();
        services.AddSingleton<ReverseSearchExtension>();
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<ReverseSearchExtension>());
    }

    static void AddContextMenu(IServiceCollection services)
    {
        services.AddSingleton<IProvider, ClipboardMenuProvider>();
        services.AddSingleton<IProvider, ReadOnlyMenuProvider>();
        services.AddSingleton<IProvider, PaneMenuProvider>();
    }

    static void AddSettings(IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var path = AppDataPath("settings.json");
            return new Settings(path, StorageErrorReporter(sp, "settings", path));
        });
        services.AddSingleton(sp => new SettingsExtension(
            sp.GetRequiredService<Settings>(),
            () => sp.GetRequiredService<TerminalServices>().Theme
        ));
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<SettingsExtension>());
    }

    /// <summary>Background updates for an installed copy, and the report of the one applied at
    /// startup - which ran in <c>Program.Main</c>, before there was a window to report in.</summary>
    static void AddUpdates(IServiceCollection services)
    {
        services.AddSingleton<IAppUpdater, VelopackUpdater>();
        services.AddSingleton(_ => StartupUpdate.Outcome);
        services.AddSingleton<UpdateExtension>();
        services.AddSingleton<IExtension>(sp => sp.GetRequiredService<UpdateExtension>());
    }

    static string AppDataPath(string fileName)
    {
        return ConfigPaths.For(fileName);
    }

    /// <summary>
    /// Surfaces a storage failure as a toast instead of swallowing it. The path is included
    /// because the usual causes - a corrupt file, a locked file, a full disk - are all things
    /// the user can only act on if they know which file to look at.
    /// </summary>
    static Action<Exception> StorageErrorReporter(IServiceProvider sp, string what, string path)
    {
        return ex =>
            sp.GetRequiredService<INotificationService>()
                .Show(
                    $"Could not read or write {what}",
                    $"{path}: {ex.Message}. Delete or fix that file if the problem persists; "
                        + $"until then your {what} will not be saved.",
                    NotificationSeverity.Warning
                );
    }
}
