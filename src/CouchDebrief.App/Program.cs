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
        if (OperatingSystem.IsWindows()) velopack.OnBeforeUninstallFastCallback(_ => StartupRegistration.Apply(false)); // uninstall drops the Run key
        velopack.Run();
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
