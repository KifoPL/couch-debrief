using CouchDebrief.RocketLeague;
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
        empty.Refresh();
        Shot(new MainWindow { DataContext = empty }, "main-empty", 960, 680);
        Shot(new MainWindow { DataContext = empty }, "main-narrow", 720, 560);

        var results = new Queue<RocketLeagueMetrics?>([Game("W", "3-1", 312, 2, 1, 4, 1, 47.2), Game("L", "1-4", 300, 6, 3, 2, 2, 31.5), null]);
        var busy = new MainViewModel(new Settings { CoachFirstName = "Agnes", AiModel = "x", AiKeyProtected = "x" })
        {
            GameRunning = true,
            Analyze = (_, _) => Task.FromResult(results.Dequeue()),
        };
        var filling = Task.WhenAll(new[] { "a", "b", "c" }.Select(n => busy.OnReplaySaved(n + ".replay")).ToList());
        while (!filling.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); // let the analysis continuations land
        busy.Replays.Insert(0, new ReplayEntry("19:24", "New replay")); // one still being read
        Shot(new MainWindow { DataContext = busy }, "main-replays", 960, 1240);
    }, CancellationToken.None);

    [Fact]
    public Task Dashboard_renders() => Session.Dispatch(() =>
    {
        var now = new DateTime(2026, 12, 17, 20, 30, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            History = DashboardFixture.HistoryWithPast(now), Clock = () => now,
            PlaySessions = [new(now.AddHours(-5).AddMinutes(-2), now.AddMinutes(-2))],
        };
        vm.Refresh();
        Assert.Equal(CoachMood.Asleep, vm.Mood);
        Assert.NotNull(vm.NextGame);
        Assert.NotNull(vm.WinRateChange);
        Shot(new MainWindow { DataContext = vm }, "dashboard", 960, 680); // the fold: hero, fix and first row must show
        Shot(new MainWindow { DataContext = vm }, "dashboard-full", 960, 1180);
        Shot(new MainWindow { DataContext = vm }, "dashboard-narrow", 720, 1300);

        var fresh = new MainViewModel(new Settings());
        fresh.Refresh();
        Shot(new MainWindow { DataContext = fresh }, "dashboard-empty", 960, 800);
    }, CancellationToken.None);

    static RocketLeagueMetrics Game(string result, string score, int length, int dc, int strict, int shots, int missed, double lastMan) => new()
    {
        File = $"{result}{score}.replay", Date = "2026-12-17 19-02-11", Map = "Stadium_P", Me = "me", Result = result, Score = score,
        LengthSeconds = length, TeamSize = 2, MyTeam = 0, Conceded = [],
        Players = new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["me"] = new Dictionary<string, double>
            {
                ["double_commits"] = dc, ["dc_strict"] = strict, ["shot_attempts"] = shots, ["missed_shots"] = missed, ["pct_last_man"] = lastMan,
            },
        },
    };

    [Fact]
    public Task Settings_window_renders() => Session.Dispatch(() =>
    {
        Shot(new SettingsWindow { DataContext = new SettingsViewModel(new Settings()) }, "settings", 600, 720);
    }, CancellationToken.None);
}
