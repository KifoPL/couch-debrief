using CouchDebrief.RocketLeague;
using Avalonia;
using Avalonia.Headless;
using Avalonia.VisualTree;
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
        var empty = new MainViewModel(new Settings()) { Clock = () => Now };
        empty.Refresh();
        Shot(new MainWindow { DataContext = empty }, "main-empty", 960, 680);
        Shot(new MainWindow { DataContext = empty }, "main-narrow", 720, 560);

        var results = new Dictionary<string, RocketLeagueMetrics?>
        {
            ["a.replay"] = Game("W", "3-1", 312, 2, 1, 4, 1, 47.2), ["b.replay"] = Game("L", "1-4", 300, 6, 3, 2, 2, 31.5), ["c.replay"] = null,
        };
        var busy = BusyWindow(results);
        Shot(new MainWindow { DataContext = busy }, "main-replays", 960, 1240);
    }, CancellationToken.None);

    /// <summary>The screenshot clock: README images must not change with the day or machine they were rendered on.</summary>
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    /// <summary>A made-up replay folder, so no real user path ends up in a screenshot.</summary>
    const string FakeReplayFolder = @"D:\Games\Rocket League\Demos";

    /// <summary>
    /// Replays saved one after another, six minutes apart and each dated by when its game started (parallel saves would
    /// shuffle which card gets which game), plus one still being read, saved last.
    /// </summary>
    static MainViewModel BusyWindow(Dictionary<string, RocketLeagueMetrics?> results)
    {
        var clock = Now.AddMinutes(-6 * results.Count);
        var busy = new MainViewModel(new Settings { CoachFirstName = "Agnes", AiModel = "x", AiKeyProtected = "x" })
        {
            GameRunning = true, Clock = () => clock,
            Analyze = (path, _) => Task.FromResult(results[path] is { } g
                ? g with { Date = clock.AddSeconds(-g.LengthSeconds).ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) }
                : null),
        };
        foreach (var path in results.Keys)
        {
            var saving = busy.OnReplaySaved(path);
            while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs(); // let the analysis continuations land
            clock = clock.AddMinutes(6);
        }
        busy.Replays.Insert(0, new ReplayEntry(Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), "New replay")); // one still being read
        busy.Refresh();
        return busy;
    }

    [Fact]
    public Task Readme_screenshots_do_not_depend_on_the_machine_or_the_day() => Session.Dispatch(() =>
    {
        var settings = new SettingsWindow { DataContext = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder }) };
        settings.Show();
        var boxes = settings.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Select(t => t.Text ?? "").ToList();
        Assert.Contains(FakeReplayFolder, boxes);
        Assert.DoesNotContain(boxes, t => t.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)
                                          || t.Contains(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), StringComparison.OrdinalIgnoreCase));
        settings.Close();

        var busy = BusyWindow(new() { ["a.replay"] = Game("W", "3-1", 312, 2, 1, 4, 1, 47.2), ["b.replay"] = Game("L", "1-4", 300, 6, 3, 2, 2, 31.5) });
        Assert.Equal(["Fr", "Sa", "Su", "Mo", "Tu", "We", "Th"], busy.Days.Select(d => d.Day)); // the week ends on the fixed Thursday
        Assert.Equal(["20:30", "20:24", "20:18"], busy.Replays.Select(r => r.Time)); // newest on top
        Assert.Equal(["Loss 1–4 · 5:00", "Win 3–1 · 5:12"], busy.Replays.Skip(1).Select(r => r.Title)); // in save order, every run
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

    /// <summary>John's take in his bubble, and every pending and error line under it, at the fold, narrow and full height.</summary>
    [Fact]
    public Task Coach_take_renders() => Session.Dispatch(() =>
    {
        MainWindow.Motion = false; // a frame must not catch the take mid-fade
        try
        {
            var now = new DateTime(2026, 12, 17, 20, 30, 0);
            (string Stage, TakeState State)[] stages =
            [
                ("nokey", TakeState.NoKey), ("pending", TakeState.Pending), ("success", TakeState.Ready),
                ("badkey", TakeState.BadKey), ("timeout", TakeState.Timeout), ("ratelimited", TakeState.RateLimited),
                ("failed", TakeState.Failed),
            ];
            foreach (var (stage, state) in stages)
            {
                var clock = now;
                var vm = new MainViewModel(state == TakeState.NoKey ? new Settings() : new Settings { AiModel = "x", AiKeyProtected = "x" })
                {
                    History = DashboardFixture.HistoryWithPast(now), Clock = () => clock, GameRunning = true,
                    PlaySessions = [new(now.AddMinutes(-41), now)],
                    // Tonight's three games, oldest first; each saved one gets John's take, the newest one ends in this stage.
                    Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path)].Game),
                    AskCoach = (game, _) => Task.FromResult(Tonight.Single(t => t.Game == game).Take),
                };
                for (var i = 0; i < Tonight.Length; i++)
                {
                    clock = Dashboard.PlayedAt(Tonight[i].Game)!.Value; // each replay is saved when its game ends, so the note names that game's time
                    var saving = vm.OnReplaySaved(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }
                clock = now;
                vm.Refresh();
                var latest = vm.Latest!;
                Assert.Equal("20:24", latest.Time);
                if (state != TakeState.Ready)
                {
                    latest.Take = "";
                    vm.SetTake(latest, state, state == TakeState.RateLimited ? 20 : null);
                }
                Assert.Equal(state, latest.TakeState);
                Assert.Equal(state == TakeState.Ready, vm.HeroTakes);
                Assert.Equal(state is not (TakeState.Ready or TakeState.Pending), vm.HeroHasAction);

                foreach (var (size, width, full) in new[] { ("960", 960.0, false), ("720", 720.0, false), ("960-full", 960.0, true), ("720-full", 720.0, true) })
                {
                    var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
                    w.Show();
                    if (full)
                    {
                        var extent = w.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First().Extent.Height;
                        w.Close();
                        w = new MainWindow { DataContext = vm, Width = width, Height = Math.Ceiling(extent) + 4 };
                        w.Show();
                    }
                    w.UpdateLayout();
                    // Nothing in the hero is cut off: the bubble, the note and its action sit fully inside the window.
                    foreach (var c in w.GetVisualDescendants().OfType<Avalonia.Controls.Control>()
                                 .Where(c => c.IsEffectivelyVisible && (c.Classes.Contains("bubble") || c.Classes.Contains("note") || c.Classes.Contains("link") && c.DataContext == vm)))
                    {
                        var corner = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), w)!.Value;
                        Assert.True(corner.X <= width && corner.Y <= w.Height, $"{stage} {size}: {c.GetType().Name} ends at {corner}");
                        if (c is Avalonia.Controls.TextBlock t) Assert.True(t.Bounds.Height >= t.DesiredSize.Height - 0.5, $"{stage} {size}: text clipped");
                    }
                    var name = stage == "success" && size == "960" ? "coach-take" : $"take-{stage}-{size}";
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
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static readonly (RocketLeagueMetrics Game, string Take)[] Tonight =
    [
        (DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: false, dc: 5),
            "Five double commits, three of them after you went behind. Down a goal, the second man waits. That's you."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 16, 0), win: true, dc: 1, goals: 2),
            "One double commit and four shots on target. That's what calling it early looks like. Keep shouting \"mine\"."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false, dc: 4),
            "Four double commits, two while already behind. Down a goal, let your teammate go first and sit back."),
    ];

    static RocketLeagueMetrics Game(string result, string score, int length, int dc, int strict, int shots, int missed, double lastMan) => new()
    {
        File = $"{result}{score}.replay", Date = "2026-12-17 19-02-11", Map = "Stadium_P", Me = "me", Result = result, Score = score,
        LengthSeconds = length, TeamSize = 2, MyTeam = 0, Conceded = [],
        Players = new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["me"] = new Dictionary<string, double>
            {
                ["double_commits"] = dc, ["dc_strict"] = strict, ["shot_attempts"] = shots, ["missed_shots"] = missed, ["pct_last_man"] = lastMan,
                ["shots"] = shots - missed, // on target, as the replay analysis reports it; the dashboard reads this, the card works it out
            },
        },
    };

    [Fact]
    public Task Settings_window_renders() => Session.Dispatch(() =>
    {
        Shot(new SettingsWindow { DataContext = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder }) }, "settings", 600, 720);
    }, CancellationToken.None);
}
