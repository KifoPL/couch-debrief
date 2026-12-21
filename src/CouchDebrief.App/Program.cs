using Avalonia;
using System;

namespace CouchDebrief.App;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // First: Velopack starts the exe with hook arguments while installing, updating and uninstalling, and exits here for those.
        var velopack = Velopack.VelopackApp.Build();
        if (OperatingSystem.IsWindows()) velopack.OnBeforeUninstallFastCallback(_ => StartupRegistration.Apply(false, installed: true)); // uninstall drops the Run key
        velopack.Run();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Append(e.ExceptionObject);
#if !DEBUG
        // A run from source may sit next to the installed copy; GameHistory keeps an older one from saving over newer numbers.
        if (!SingleInstance.Claim()) return;
#endif
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
