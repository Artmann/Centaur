using Avalonia;
using Avalonia.Win32;
using Velopack;

namespace Centaur.App;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: Velopack's install, uninstall and update hooks start the exe with
        // arguments of their own and expect it to exit straight away. Auto-apply is off because
        // applying kills every other Centaur running from the install - StartupUpdate decides.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        StartupUpdate.ApplyIfSafe(args);

        // A shutdown has to reach the window while every pane is still open; see
        // SessionEndWatcher. If Windows refuses, SessionAutosave's grace period still holds.
        SessionEndWatcher.AskToShutDownBeforeChildren();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.AngleEgl] })
            .WithInterFont()
            .LogToTrace();
}
