using CouchDebrief.RocketLeague;
using Avalonia;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>Every class that renders on <see cref="ScreenshotTests.Session"/>: one at a time, since xUnit runs classes in parallel
/// and the shared headless session fails with "a different thread owns it" when two dispatch at once.</summary>
[CollectionDefinition(Name)]
public sealed class HeadlessUi { public const string Name = "Headless UI"; }

/// <summary>Renders the real windows headlessly. Set SCREENSHOT_DIR to keep the PNGs for a look.</summary>
[Collection(HeadlessUi.Name)]
public partial class ScreenshotTests
{
    /// <summary>One headless app for every UI test. Per-test isolation resets the UI dispatcher before each test, and whichever
    /// thread asks for it next becomes the UI thread. A window from the test before still finishes its last frame on the thread
    /// pool and posts back to the UI thread, so now and then that pool thread won the race and the next test failed with
    /// "a different thread owns it". Kept for the whole run, the dispatcher stays on the session thread.</summary>
    internal static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp), AvaloniaTestIsolationLevel.PerAssembly);

    class TestApp : CouchDebrief.App.App
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
            .UseSkia().WithInterFont() // as Program does
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    /// <summary>
    /// Regression: the Svg control finishes loading a source on a pool thread and then calls Dispatcher.UIThread, sometimes
    /// after its test has ended. Between tests that call must reach the session's dispatcher; with a fresh app per test
    /// it made the pool thread the UI thread, and the next test's setup failed with "a different thread owns it".
    /// </summary>
    [Fact]
    public async Task A_late_background_ui_call_between_tests_lands_on_the_session_dispatcher()
    {
        var session = await Session.Dispatch(() => Avalonia.Threading.Dispatcher.UIThread.Thread, CancellationToken.None);
        var late = await Task.Run(() => Avalonia.Threading.Dispatcher.UIThread.Thread);
        Assert.Same(session, late);
    }

    static void Shot(Avalonia.Controls.Window w, string name, double width, double height)
    {
        w.Width = width; w.Height = height;
        w.Show();
        Keep(w, name);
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
        busy.DashboardOpen = true; // the session list
        Shot(new MainWindow { DataContext = busy }, "main-replays", 960, 1240);
    }, CancellationToken.None);

    /// <summary>The screenshot clock: README images must not change with the day or machine they were rendered on.</summary>
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    /// <summary>A made-up replay folder, so no real user path ends up in a screenshot.</summary>
    internal const string FakeReplayFolder = @"D:\Games\Rocket League\Demos";

    /// <summary>
    /// Replays saved one after another, six minutes apart and each dated by when its game started (parallel saves would
    /// shuffle which card gets which game), plus one still being read, saved last.
    /// </summary>
    static MainViewModel BusyWindow(Dictionary<string, RocketLeagueMetrics?> results)
    {
        var clock = Now.AddMinutes(-6 * results.Count);
        var busy = new MainViewModel(new Settings { CoachFirstName = "Agnes", AiModel = "x", AiKeyProtected = "x", SaveReminderAsked = true })
        {
            Clock = () => clock, GameStartedAt = DashboardFixture.Started(clock.AddMinutes(-8)), GameRunning = true,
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
        var vm = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder });
        var settings = new SettingsWindow { DataContext = vm };
        settings.Show();
        List<string> boxes = [];
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            vm.Section = section;
            settings.UpdateLayout();
            boxes.AddRange(settings.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Select(t => t.Text ?? ""));
        }
        Assert.Contains(FakeReplayFolder, boxes);
        Assert.DoesNotContain(boxes, t => t.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)
                                          || t.Contains(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), StringComparison.OrdinalIgnoreCase));
        settings.Close();

        var busy = BusyWindow(new() { ["a.replay"] = Game("W", "3-1", 312, 2, 1, 4, 1, 47.2), ["b.replay"] = Game("L", "1-4", 300, 6, 3, 2, 2, 31.5) });
        Assert.Equal(["Fr", "Sa", "Su", "Mo", "Tu", "We", "Th"], busy.Days.Select(d => d.Day)); // the week ends on the fixed Thursday
        Assert.Equal(["20:30", "20:19", "20:12"], busy.Replays.Select(r => r.Time)); // when each was played, newest on top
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
        vm.DashboardOpen = true;
        Shot(new MainWindow { DataContext = vm }, "dashboard", 960, 680); // the fold: hero, fix and first row must show
        Shot(new MainWindow { DataContext = vm }, "dashboard-full", 960, 1180);
        Shot(new MainWindow { DataContext = vm }, "dashboard-narrow", 720, 1300);

        var fresh = new MainViewModel(new Settings()) { DashboardOpen = true };
        fresh.Refresh();
        Shot(new MainWindow { DataContext = fresh }, "dashboard-empty", 960, 800);
    }, CancellationToken.None);

    /// <summary>John's take in his bubble, and every pending and error line under it, at the fold, narrow and full height.</summary>
    [Fact]
    public Task Coach_take_renders() => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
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
                    History = DashboardFixture.HistoryWithPast(now), Clock = () => clock, GameStartedAt = () => now.AddMinutes(-41), GameRunning = true,
                    PlaySessions = [new(now.AddMinutes(-41), now)],
                    // Tonight's three games, oldest first; each saved one gets John's take, the newest one ends in this stage.
                    Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path)].Game),
                    AskCoach = (game, _, _) => Task.FromResult(Tonight.Single(t => t.Game == game).Take),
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
                Assert.Equal(state is not (TakeState.Ready or TakeState.Pending), vm.Newest().HasAction);

                foreach (var (size, width, full) in new[] { ("960", 960.0, false), ("720", 720.0, false), ("960-full", 960.0, true), ("720-full", 720.0, true) })
                {
                    var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
                    w.Show();
                    if (full)
                    {
                        var extent = w.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First(s => s.IsEffectivelyVisible).Extent.Height;
                        w.Close();
                        w = new MainWindow { DataContext = vm, Width = width, Height = Math.Ceiling(extent) + 4 };
                        w.Show();
                    }
                    w.UpdateLayout();
                    // Nothing in the conversation is cut off: the bubble, the note and its action sit fully inside the window.
                    foreach (var c in w.GetVisualDescendants().OfType<Avalonia.Controls.Control>()
                                 .Where(c => c.IsEffectivelyVisible && (c.Classes.Contains("words") || c.Classes.Contains("note") || c.Classes.Contains("link") && c.DataContext is (MainViewModel or TalkItem))))
                    {
                        var corner = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), w)!.Value;
                        Assert.True(corner.X <= width && corner.Y <= w.Height, $"{stage} {size}: {c.GetType().Name} ends at {corner}");
                        if (c is Avalonia.Controls.TextBlock t) Assert.True(t.Bounds.Height >= t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - 0.5, $"{stage} {size}: text clipped");
                    }
                    Keep(w, stage == "success" && size == "960" ? "coach-take" : $"take-{stage}-{size}");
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
        (DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false, dc: 4, missed: 5),
            "Five missed shots when a normal loss of yours has two. Take the touch to set it up before you shoot."),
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
        // The README shot: a player found, as most people will see it.
        var vm = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder, PlayerId = "epic:k", PlayerName = "Kestrel" }) { FolderExists = _ => true };
        vm.SetPlayers([new("epic:k", "Kestrel", "Epic", 14, 15), new("76561198000000002", "nightowl_rl", "Steam", 11, 15)], "epic:k");
        Shot(new SettingsWindow { DataContext = vm }, "settings", 860, 720);
        vm.Section = SettingsSection.Coach;
        Shot(new SettingsWindow { DataContext = vm }, "settings-coach", 860, 720);
    }, CancellationToken.None);

    /// <summary>
    /// Saves the frame when SCREENSHOT_DIR is set, with a main window in front. SCREENSHOT_SCALE (say 2) renders it at that many pixels per point instead,
    /// for the website's high-DPI screenshots.
    /// </summary>
    internal static void Keep(Avalonia.Controls.Window w, string name)
    {
        // Headless windows start inactive, where the header coach holds his resting still (#61): shots show him in front.
        if (w is MainWindow { IsActive: false })
        {
            w.Activate();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { } dir) return;
        Directory.CreateDirectory(dir);
        using var f = File.Create(Path.Combine(dir, $"{name}.png"));
        if (double.TryParse(Environment.GetEnvironmentVariable("SCREENSHOT_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var scale) && scale > 1)
        {
            using var sharp = new Avalonia.Media.Imaging.RenderTargetBitmap(
                new PixelSize((int)Math.Ceiling(w.Bounds.Width * scale), (int)Math.Ceiling(w.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
            sharp.Render(w);
            sharp.Save(f, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        else frame!.Save(f, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    /// <summary>Opens a window at a size, or at the full height of its content, and checks nothing in it is cut off on the right.</summary>
    internal static Avalonia.Controls.Window Open(Func<Avalonia.Controls.Window> make, double width, double height, bool full, string what)
    {
        var w = make(); w.Width = width; w.Height = height;
        w.Show();
        if (full)
        {
            var sv = w.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>()
                .Where(s => s.IsEffectivelyVisible && s.TemplatedParent is null).MaxBy(s => s.Extent.Height - s.Viewport.Height)!;
            var tall = Math.Ceiling(height + sv.Extent.Height - sv.Viewport.Height) + 4;
            w.Close();
            w = make(); w.Width = width; w.Height = Math.Max(height, tall);
            w.Show();
        }
        w.UpdateLayout();
        foreach (var t in w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
        {
            var corner = t.TranslatePoint(new Point(t.Bounds.Width, t.Bounds.Height), w)!.Value;
            Assert.True(corner.X <= width + 0.5, $"{what}: \"{t.Text}\" ends at {corner}");
            Assert.True(t.Bounds.Height >= t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - 0.5, $"{what}: \"{t.Text}\" clipped");
        }
        return w;
    }

    /// <summary>The animated John beside the conversation.</summary>
    internal static CouchDebrief.App.John.JohnView HeaderJohn(Avalonia.Controls.Window w) =>
        Avalonia.Controls.ControlExtensions.FindControl<CouchDebrief.App.John.JohnView>(Avalonia.Controls.ControlExtensions.FindControl<TalkView>(w, "TalkPane")!, "John")!;

    static string Source(Avalonia.Controls.Window w, string name) =>
        w.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>().Single(s => s.Name == name).Source ?? "";

    /// <summary>The AI provider pills: one named group, each pick shows its fields and nothing is cut off at either width.</summary>
    [Theory]
    [InlineData("fresh")]
    [InlineData("gemini")]
    [InlineData("anthropic-wrong-key")]
    [InlineData("custom")]
    [InlineData("saved-openai-switched")]
    public Task Settings_provider_pills_render(string stage) => Session.Dispatch(() =>
    {
        foreach (var (size, width) in new[] { ("600", 600.0), ("480", 480.0) })
        {
            var vm = new SettingsViewModel(stage == "saved-openai-switched"
                ? new Settings { ReplayFolderOverride = FakeReplayFolder, AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" }
                : new Settings { ReplayFolderOverride = FakeReplayFolder }) { Section = SettingsSection.Ai };
            switch (stage)
            {
                case "gemini": vm.IsGemini = true; break;
                case "anthropic-wrong-key": vm.IsAnthropic = true; vm.NewApiKey = "AIza-test-key-not-real-0000000000"; break;
                case "custom": vm.IsCustom = true; break;
                case "saved-openai-switched": vm.IsGemini = true; vm.SaveCommand.Execute(null); break;
            }
            var w = Open(() => new SettingsWindow { DataContext = vm }, width, 720, true, $"provider {stage} {size}");
            CheckProviderPills(w);
            var endpointShown = w.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>()
                .Any(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Endpoint" && t.IsEffectivelyVisible);
            Assert.Equal(stage == "custom", endpointShown);
            Keep(w, $"settings-provider-{stage}-{size}");
            w.Close();
        }
    }, CancellationToken.None);

    /// <summary>The pills in two labelled rows, "Your plan" then "API key", as one radio group named for screen readers.</summary>
    internal static void CheckProviderPills(Avalonia.Controls.Window w)
    {
        var pills = w.GetVisualDescendants().OfType<Avalonia.Controls.RadioButton>().Where(r => r.GroupName == "provider").ToList();
        Assert.Equal(["ChatGPT", "GitHub Copilot", "OpenAI", "Anthropic", "Gemini", "Custom"], pills.Select(p => p.Content as string));
        Assert.Equal(["Your plan", "Your plan", "API key", "API key", "API key", "API key"],
            pills.Select(p => Avalonia.Automation.AutomationProperties.GetName((Avalonia.Controls.Control)p.GetVisualParent()!)));
        var group = pills.Select(p => p.GetVisualParent()!.GetVisualParent()).Distinct().Single();
        Assert.Equal("How the coach reaches an AI", Avalonia.Automation.AutomationProperties.GetName((Avalonia.Controls.Control)group!));
        Assert.True(pills.Count(p => p.IsChecked == true) <= 1);
    }

    /// <summary>With a take on screen the saved coach's face follows the result: disappointed at the 20:24 loss, never laughing.</summary>
    [Theory]
    [InlineData(CoachId.John)]
    [InlineData(CoachId.Marzipan)]
    [InlineData(CoachId.Jason)]
    [InlineData(CoachId.Vanessa)]
    [InlineData(CoachId.Yuki)]
    [InlineData(CoachId.Tm8)]
    public Task A_take_shows_the_saved_coach(CoachId coach) => Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var now = new DateTime(2026, 12, 17, 20, 30, 0);
            var clock = now;
            var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x", Coach = coach, CoachFirstName = "" })
            {
                History = DashboardFixture.HistoryWithPast(now), Clock = () => clock, GameStartedAt = () => now.AddMinutes(-41), GameRunning = true,
                PlaySessions = [new(now.AddMinutes(-41), now)],
                Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path)].Game),
                AskCoach = (game, _, _) => Task.FromResult(Tonight.Single(t => t.Game == game).Take),
            };
            for (var i = 0; i < Tonight.Length; i++)
            {
                clock = Dashboard.PlayedAt(Tonight[i].Game)!.Value;
                var saving = vm.OnReplaySaved(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                while (!saving.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            clock = now;
            vm.Refresh();
            Assert.True(vm.HeroTakes);
            Assert.Equal((coach == CoachId.John ? "unimpressed" : "roast", "loss"), (vm.HeroPose, vm.JohnReaction));

            foreach (var (size, width) in new[] { ("960x680", 960.0), ("720x680", 720.0) })
            {
                var w = Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"take {coach} {size}");
                Assert.Equal((coach, "loss"), (HeaderJohn(w).Coach, HeaderJohn(w).Reaction));
                Keep(w, $"talk-take-{coach.ToString().ToLowerInvariant()}-{size}");
                w.Close();
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

}
