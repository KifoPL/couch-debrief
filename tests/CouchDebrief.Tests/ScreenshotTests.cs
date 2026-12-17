using Avalonia;
using Avalonia.Headless;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>Renders the real windows headlessly. Set SCREENSHOT_DIR to keep the PNGs for a look.</summary>
public class ScreenshotTests
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    class TestApp : CouchDebrief.App.App
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    static void Shot(Avalonia.Controls.Window w, string name, double width, double height)
    {
        w.Width = width; w.Height = height;
        w.Show();
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is { } dir)
        {
            Directory.CreateDirectory(dir);
            using var f = File.Create(Path.Combine(dir, $"{name}.png"));
            frame!.Save(f, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        w.Close();
    }

    [Fact]
    public Task Main_window_renders() => Session.Dispatch(() =>
    {
        var empty = new MainViewModel(new Settings());
        Shot(new MainWindow { DataContext = empty }, "main-empty", 960, 680);
        Shot(new MainWindow { DataContext = empty }, "main-narrow", 720, 560);

        var busy = new MainViewModel(new Settings { CoachFirstName = "Agnes", AiModel = "x", AiKeyProtected = "x" }) { GameRunning = true };
        foreach (var n in new[] { "2026-12-17 19-02-11 Ranked Doubles", "2026-12-17 19-09-40 Ranked Doubles", "2026-12-17 19-16-03 Ranked Doubles" })
            busy.OnReplaySaved(n + ".replay");
        Shot(new MainWindow { DataContext = busy }, "main-replays", 960, 680);
    }, CancellationToken.None);

    [Fact]
    public Task Settings_window_renders() => Session.Dispatch(() =>
    {
        Shot(new SettingsWindow { DataContext = new SettingsViewModel(new Settings()) }, "settings", 600, 720);
    }, CancellationToken.None);
}
