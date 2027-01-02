using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The last session's games stay listed after Rocket League starts: what arrives late for them, and what the next session makes of them.</summary>
[Collection(HeadlessUi.Name)]
public class LastSessionTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    /// <summary>Everything the app keeps between two starts, and answers the test gives when it wants to.</summary>
    sealed class Rig
    {
        public DateTime Clock = Now;
        public DateTime? Started = Now.AddMinutes(-41);
        public GameHistory History = DashboardFixture.History(Now.AddDays(-1));
        public InMemoryDebriefStore Words = new();
        public readonly Dictionary<string, TaskCompletionSource<RocketLeagueMetrics?>> Reads = [];
        public readonly Dictionary<string, TaskCompletionSource<string>> Takes = [];
        public readonly List<TaskCompletionSource<string>> Summaries = [];
        public MainViewModel Vm = null!;

        public MainViewModel Launch(Settings? settings = null)
        {
            Vm = new(settings ?? new Settings { AiModel = "x", AiKeyProtected = "x" })
            {
                Runtime = new() { Stage = RuntimeStage.Missing, Fetch = (_, _) => new TaskCompletionSource().Task, IsOnDisk = () => false },
                Clock = () => Clock, GameStartedAt = () => Started, History = History, Debriefs = Words, TakeTimeout = TimeSpan.FromMinutes(1),
                Analyze = (path, _) => (Reads[path] = new()).Task,
                AskCoach = (g, _, _) => (Takes[g.File] = new()).Task,
                AskSession = (_, _, _) => { Summaries.Add(new()); return Summaries[^1].Task; },
            };
            Vm.Refresh();
            Vm.Restore();
            return Vm;
        }
        public void Start() { Started = Clock; Vm.GameRunning = true; }
        public void Close() { Started = null; Vm.GameRunning = false; }
        public Task Save(string name) => Vm.OnReplaySaved(name);
        public void Read(string name, RocketLeagueMetrics? game) { Reads[name].SetResult(game); Pump(() => Vm.Replays.All(r => !(r.Path == name && r.Reading && r.TakeState == TakeState.None))); }
        public static void Pump(Func<bool>? until = null)
        {
            for (var i = 0; i < 400 && (i < 10 || until?.Invoke() == false); i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        }
    }

    static RocketLeagueMetrics Played(int minutesAgo, bool win = false, double dc = 4) => DashboardFixture.Game(Now.AddMinutes(-minutesAgo), win, dc);

    static Task Ui(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static void AssertQuiet(MainViewModel vm)
    {
        Assert.Null(vm.Latest);
        Assert.Null(vm.Summary);
        Assert.Empty(vm.SummaryDots);
        Assert.False(vm.HeroShare is not null || vm.HeroTakes || vm.HeroSession);
        Assert.True(vm.Newest() is { Downloads: false, HasAction: false });
        if (vm.GameRunning) Assert.IsType<TalkNow>(vm.Newest());
        else Assert.True(vm.Newest() is TalkNow or TalkSummary, $"{vm.Newest()}"); // never a game of that session
        Assert.DoesNotContain(vm.Talk.OfType<TalkTake>(), t => t.ShowsVerdict || t.LinksBelow);
        Assert.Equal(vm.GameRunning ? JohnState.Watching : JohnState.Idle, vm.JohnState);
        Assert.Equal(vm.GameRunning ? "John is watching. Save a replay and he'll have notes." : "John is on the couch until Rocket League starts.", vm.HeroNote);
    }

    /// <summary>The replay of the last session is still being read when the game starts again.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task A_read_that_lands_after_the_next_start_stays_with_the_last_session(bool firstNewGameCameBefore) => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch();
        _ = rig.Save("old");
        rig.Close();
        Assert.Empty(rig.Summaries);
        rig.Clock = Now.AddMinutes(5);
        rig.Start();
        AssertQuiet(vm);
        if (firstNewGameCameBefore)
        {
            rig.Clock = Now.AddMinutes(15);
            _ = rig.Save("new");
            rig.Read("new", DashboardFixture.Game(Now.AddMinutes(8), true));
            rig.Read("old", Played(6));
            Assert.Equal("new", Assert.Single(vm.Replays).Path);
            Assert.Same(vm.Replays[0], vm.Latest);
        }
        else
        {
            rig.Read("old", Played(6));
            AssertQuiet(vm);
            Assert.Equal(("Last session", "old"), (vm.SessionHeader, Assert.Single(vm.Replays).Path));
            rig.Takes[Played(6).File].SetResult("Late words.");
            Rig.Pump();
            AssertQuiet(vm);
            Assert.Equal("Late words.", vm.Replays[0].Take);
            rig.Clock = Now.AddMinutes(15);
            _ = rig.Save("new");
            rig.Read("new", DashboardFixture.Game(Now.AddMinutes(8), true));
        }
        Assert.StartsWith("1 replay this session", vm.Status);
        rig.Clock = Now.AddMinutes(16);
        rig.Close();
        Assert.Equal((1, 0), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Single(rig.Summaries);
        Assert.Equal([DashboardFixture.Game(Now.AddMinutes(8), true).File], rig.Words.Sessions()[^1].Files);
    });

    /// <summary>The game closed with the old replay unread, so its summary waited; the start calls that off for good.</summary>
    [Fact]
    public Task A_summary_that_waited_is_not_made_in_the_next_session() => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20, true));
        _ = rig.Save("b");
        rig.Close();
        Assert.Equal((TakeState.Pending, 0), (vm.SummaryState, rig.Summaries.Count));
        rig.Clock = Now.AddMinutes(5);
        rig.Start();
        rig.Clock = Now.AddMinutes(6);
        rig.Close(); // nothing saved; b is still being read
        rig.Read("b", Played(6));
        AssertQuiet(vm);
        Assert.Empty(rig.Summaries);
        Assert.Equal("Last session", vm.SessionHeader);
        Assert.Equal([Played(20, true).File], Assert.Single(rig.Words.Sessions()).Files);
    });

    /// <summary>John was asked for the summary, and the game starts before he answers.</summary>
    [Fact]
    public Task A_summary_that_comes_after_the_start_is_dropped() => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20, true));
        rig.Close();
        rig.Clock = Now.AddMinutes(1);
        rig.Start();
        Assert.Single(rig.Summaries).SetResult("Too late.");
        Rig.Pump();
        AssertQuiet(vm);
        Assert.Equal(("", TakeState.None), (vm.SummaryTake, vm.SummaryState));
    });

    /// <summary>The same match saved again, or a replay nobody can read, is the first new one: the old games go and count for nothing.</summary>
    [Theory, InlineData("duplicate"), InlineData("unreadable"), InlineData("not me")]
    public Task An_odd_first_replay_brings_no_old_game_into_the_session(string kind) => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20, true));
        rig.Close();
        rig.Clock = Now.AddMinutes(5);
        rig.Start();
        var sessions = rig.Words.Sessions().Count;
        _ = rig.Save("odd");
        if (kind == "unreadable") { rig.Reads["odd"].SetException(new InvalidOperationException("broken")); Rig.Pump(() => !vm.Replays[0].Reading); }
        else rig.Read("odd", kind == "duplicate" ? Played(20, true) with { File = "copy.replay" } : null);
        var only = Assert.Single(vm.Replays);
        Assert.Equal((kind == "duplicate", false, "This session"), (only.Duplicate, only.Reading, vm.SessionHeader));
        Assert.Empty(vm.SummaryDots);
        rig.Close();
        Assert.Null(vm.Summary);
        Assert.Equal(sessions, rig.Words.Sessions().Count);
    });

    /// <summary>Launched with the game running and the last session's take still fresh: it is on its card, and John does not say it.</summary>
    [Fact]
    public Task Launched_into_a_running_game_John_leaves_the_old_take_on_its_card() => Ui(() =>
    {
        var rig = new Rig { Started = Now.AddSeconds(-20) };
        var old = Played(8);
        rig.History.Add(old, Now.ToUniversalTime());
        rig.Words.Save(new GameDebrief(old.File, Dashboard.PlayedAt(old)!.Value, "L", "Old words."));
        rig.Words.Save(new SessionDebrief(Now.AddMinutes(-41), Now.AddMinutes(-3), [old.File], 0, 1, "Old summary."));
        var vm = rig.Launch();
        Assert.Equal(("Last session", "Old words."), (vm.SessionHeader, Assert.Single(vm.Replays).Take));
        AssertQuiet(vm);
    });

    /// <summary>The app is quit while Rocket League runs, so that session has no summary on file; its games are still the last ones played.
    /// John neither sums it up nor speaks about it.</summary>
    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public Task Quit_before_the_game_closed_the_last_games_are_still_listed_after_a_restart(bool anOlderSessionIsOnFile, bool gameRunsAtTheStart) => Ui(() =>
    {
        var rig = new Rig();
        if (anOlderSessionIsOnFile)
        {
            var older = DashboardFixture.Game(Now.AddDays(-3), true);
            rig.History.Add(older, Now.AddDays(-3).ToUniversalTime());
            rig.Words.Save(new SessionDebrief(Now.AddDays(-3).AddMinutes(-20), Now.AddDays(-3).AddMinutes(9), [older.File], 1, 0, "Old."));
        }
        rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(6));
        // Quit from the tray, Rocket League closed and started again, then the app.
        rig.Clock = Now.AddMinutes(5);
        rig.Started = gameRunsAtTheStart ? Now.AddMinutes(4.5) : null;
        var vm = rig.Launch();
        Assert.Equal((Played(6).File, "Last session"), (Assert.Single(vm.Replays).Game!.File, vm.SessionHeader));
        AssertQuiet(vm);
        if (!gameRunsAtTheStart) rig.Start();
        Assert.Equal((Played(6).File, "Last session"), (Assert.Single(vm.Replays).Game!.File, vm.SessionHeader));
        rig.Close();
        AssertQuiet(vm);
        Assert.Empty(rig.Summaries);
        Assert.Equal(anOlderSessionIsOnFile ? 1 : 0, rig.Words.Sessions().Count);
    });

    /// <summary>Which games that session has: all the play log saw, also with an hour between two saves; without it, those with short gaps.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task The_session_nobody_summed_up_starts_where_the_play_log_or_the_gap_says(bool logged) => Ui(() =>
    {
        var rig = new Rig { Started = null };
        foreach (var g in new[] { Played(100), Played(25), Played(12) }) rig.History.Add(g, Now.ToUniversalTime());
        rig.Launch();
        if (logged) rig.Vm.PlaySessions = [new(Now.AddDays(-1), Now.AddDays(-1).AddHours(1)), new(Now.AddMinutes(-110), Now.AddMinutes(-2))];
        rig.Vm.Replays.Clear();
        rig.Vm.Restore();
        Assert.Equal(logged ? 3 : 2, rig.Vm.Replays.Count);
    });

    /// <summary>Another player is picked while the old games are listed and one of them is still being read.</summary>
    [Fact]
    public Task A_new_player_gets_none_of_the_old_games() => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20, true));
        _ = rig.Save("b");
        rig.Close();
        rig.Clock = Now.AddMinutes(5);
        rig.Start();
        var asked = rig.Reads.Count;
        rig.History.SetPlayer("p1");
        rig.History.SetPlayer("p2");
        _ = vm.OnPlayerChanged();
        rig.Reads["b"].SetResult(Played(6) with { PlayerId = "p1" });
        rig.Takes[Played(20, true).File].SetResult("Late.");
        Rig.Pump();
        Assert.Empty(vm.Replays);
        Assert.Equal((asked, "This session"), (rig.Reads.Count, vm.SessionHeader));
        AssertQuiet(vm);
        rig.Close();
        Rig.Pump();
        Assert.Null(vm.Summary);
    });

    /// <summary>No key, or the Copilot download still runs: a read that ends late, of the last session or of this one, must not take the offer
    /// or the wait away from the newest game.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public Task A_late_read_does_not_quiet_the_newest_game(bool noKey, bool ofTheLastSession) => Ui(() =>
    {
        var rig = new Rig();
        var vm = rig.Launch(noKey ? new Settings() : new Settings { UseCopilot = true, CopilotTokenProtected = "x" });
        _ = rig.Save("old");
        if (ofTheLastSession)
        {
            rig.Close();
            rig.Clock = Now.AddMinutes(5);
            rig.Start();
        }
        rig.Clock = Now.AddMinutes(15);
        _ = rig.Save("new");
        rig.Read("new", DashboardFixture.Game(Now.AddMinutes(8), true));
        var (state, action) = noKey ? (TakeState.NoKey, "Set up the coach") : (TakeState.NoRuntime, vm.HeroAction);
        Assert.Equal((state, action), (vm.Latest!.TakeState, vm.HeroAction));
        rig.Read("old", Played(6));
        Assert.Equal((state, action), (vm.Latest.TakeState, vm.HeroAction));
        Assert.Single(vm.Replays, r => r.TakeState == state);
    });

    /// <summary>Started and closed, over and over, across a midnight and app restarts.</summary>
    [Fact]
    public Task Any_order_of_starts_closes_and_restarts_keeps_the_sessions_apart() => Ui(() =>
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var random = new Random(seed);
            var rig = new Rig { Started = null, Clock = Now.Date.AddHours(21) };
            var vm = rig.Launch();
            HashSet<string> mine = [];
            var (n, log) = (0, "");
            for (var step = 0; step < 14; step++)
            {
                rig.Clock = rig.Clock.AddMinutes(random.Next(2, 40));
                switch (random.Next(5))
                {
                    case 0 when !vm.GameRunning: rig.Start(); mine.Clear(); log += " start"; break;
                    case 1 when vm.GameRunning: rig.Close(); foreach (var s in rig.Summaries) s.TrySetResult("Sum."); log += " close"; break;
                    case 2 or 3 when vm.GameRunning && rig.Started is { } since:
                        var game = DashboardFixture.Game(rig.Clock.AddMinutes(-1) > since ? rig.Clock.AddMinutes(-1) : since, random.Next(2) == 0);
                        var name = $"r{n++}";
                        _ = rig.Save(name);
                        rig.Reads[name].SetResult(game);
                        SpinWait.SpinUntil(() => { Dispatcher.UIThread.RunJobs(); return rig.Takes.ContainsKey(game.File); }, 5000);
                        rig.Takes[game.File].TrySetResult("Take.");
                        mine.Add(game.File);
                        log += " save";
                        break;
                    case 4: vm = rig.Launch(); if (!vm.GameRunning) mine = [.. vm.Replays.Select(r => r.Game!.File)]; log += " app"; break;
                }
                vm.Refresh();
                Dispatcher.UIThread.RunJobs();
                var why = $"seed {seed}:{log}";
                if (vm.LastSession)
                {
                    Assert.True(vm.Latest is null && vm.Summary is null && vm.SummaryDots.Count == 0, why);
                    Assert.True(vm.Replays.All(r => !vm.GameRunning || Dashboard.PlayedAt(r.Game!) < rig.Started), why);
                    Assert.True(vm.SessionHeader != "This session", why);
                }
                else if (vm.GameRunning) Assert.True(mine.SetEquals(vm.Replays.Select(r => r.Game!.File)), why);
                Assert.True(rig.Words.Sessions().All(s => s.Files.Count == s.Wins + s.Losses), why);
                Assert.True(rig.Words.Sessions().SelectMany(s => s.Files).GroupBy(f => f).All(g => g.Count() == 1), why);
            }
        }
    });

    /// <summary>A restored card without links gets them in the open window when its replay is read again, and stays open.</summary>
    [Fact]
    public Task Links_appear_on_an_open_card_when_its_replay_is_read_again() => Ui(() =>
    {
        var rig = new Rig { Started = null };
        RocketLeagueMetrics Game(int? frame) => ConcededTests.Game("1-4", [.. ConcededTests.Four.Select(m => m with { StartFrame = frame })], at: Now.AddMinutes(-7));
        rig.History.Add(Game(null), Now.ToUniversalTime());
        rig.Words.Save(new GameDebrief(Game(null).File, Now, "L", "Wait for the second man."));
        rig.Words.Save(new SessionDebrief(Now.AddMinutes(-41), Now, [Game(null).File], 0, 1, "One loss."));
        var vm = rig.Launch();
        vm.Replays[0].ConcededOpen = true;
        vm.DashboardOpen = true;
        var call = (vm.Replays[0].Verdict, vm.Replays[0].VerdictMark, vm.Replays[0].Take, vm.SummaryRecord, vm.SummaryLine, vm.StripTake);
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 1500 };
        w.Show();
        List<Button> Links() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); return [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("showme") && b.IsEffectivelyVisible)]; }
        Assert.Empty(Links());
        ScreenshotTests.Keep(w, "last-01-no-links-yet");
        rig.History.Add(Game(500), Now.ToUniversalTime());
        vm.ShowRecounted();
        Assert.Equal(4, Links().Count);
        Assert.Equal(call, (vm.Replays[0].Verdict, vm.Replays[0].VerdictMark, vm.Replays[0].Take, vm.SummaryRecord, vm.SummaryLine, vm.StripTake));
        ScreenshotTests.Keep(w, "last-02-links");

        var open = w.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("disclose"));
        rig.Clock = Now.AddMinutes(2);
        rig.Start();
        Assert.Equal(4, Links().Count);
        Assert.Same(open, w.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("disclose")));
        Assert.True(open.IsChecked);
        ScreenshotTests.Keep(w, "last-03-game-started");
        rig.Clock = Now.AddMinutes(4);
        rig.Close();
        Assert.Equal(4, Links().Count);
        ScreenshotTests.Keep(w, "last-04-closed-with-nothing-saved");
        rig.Clock = Now.AddDays(1);
        rig.Start();
        Links();
        ScreenshotTests.Keep(w, "last-05-started-the-next-day");
        rig.Clock = Now.AddDays(1).AddMinutes(10);
        _ = rig.Save("new");
        Links();
        ScreenshotTests.Keep(w, "last-06-first-new-replay");
        w.Close();
    });

    /// <summary>The app is quit while the game runs and one more game is saved after that: the start scan finds it, and it is the last game played.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task A_game_saved_after_the_app_was_quit_joins_the_last_session_once_the_scan_reads_it(bool gameRunsAgain) => Ui(() =>
    {
        var rig = new Rig();
        rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20));
        rig.Clock = Now.AddMinutes(5);
        rig.Started = gameRunsAgain ? Now.AddMinutes(4) : null;
        var vm = rig.Launch();
        var open = vm.Replays[0];
        open.ConcededOpen = true;
        rig.History.Add(Played(6, true), Now.ToUniversalTime()); // as the scan does, and then App.Landed
        vm.Refresh();
        vm.CatchUp();
        Assert.Equal([Played(6, true).File, Played(20).File], vm.Replays.Select(r => r.Game!.File));
        Assert.Equal("Last session", vm.SessionHeader);
        Assert.True(vm.Replays[1] == open && open.ConcededOpen);
        AssertQuiet(vm);
    });

    /// <summary>The scan reads a session played after the listed one: it takes its place, and the old summary, which is not about it, goes.</summary>
    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public Task A_newer_session_that_the_scan_reads_takes_the_place_of_the_listed_one(bool summedUp, bool gameRunsAgain) => Ui(() =>
    {
        var rig = new Rig { Started = null };
        rig.History.Add(Played(200), Now.ToUniversalTime());
        if (summedUp) rig.Words.Save(new SessionDebrief(Now.AddMinutes(-220), Now.AddMinutes(-195), [Played(200).File], 0, 1, "Old."));
        if (gameRunsAgain) rig.Started = Now.AddSeconds(-90);
        var vm = rig.Launch();
        Assert.Equal((Played(200).File, summedUp && !gameRunsAgain), (Assert.Single(vm.Replays).Game!.File, vm.HasSummary));
        foreach (var g in new[] { Played(20), Played(6, true) }) rig.History.Add(g, Now.ToUniversalTime());
        for (var i = 0; i < 2; i++) // the scan says so more than once
        {
            vm.Refresh();
            vm.CatchUp();
            Assert.Equal([Played(6, true).File, Played(20).File], vm.Replays.Select(r => r.Game!.File));
        }
        Assert.Equal(("Last session", false, ""), (vm.SessionHeader, vm.Restored, vm.StripTake));
        AssertQuiet(vm);
        if (!gameRunsAgain) rig.Start();
        rig.Close();
        Assert.Empty(rig.Summaries);
        Assert.Equal(summedUp ? 1 : 0, rig.Words.Sessions().Count);
    });

    /// <summary>Quit during a session that goes past midnight; opened again that night and the next evening.</summary>
    [Theory, InlineData(0, 40, "Last night's session"), InlineData(19, 0, "Last night's session"), InlineData(43, 0, "Thursday's session")]
    public Task A_session_across_midnight_that_nobody_summed_up_is_one_session(int hour, int minute, string header) => Ui(() =>
    {
        var midnight = Now.Date.AddDays(1);
        var rig = new Rig { Started = null, Clock = midnight.AddHours(hour).AddMinutes(minute) };
        foreach (var at in new[] { -25, -5, 12 }) rig.History.Add(DashboardFixture.Game(midnight.AddMinutes(at), true), midnight.ToUniversalTime());
        var vm = rig.Launch();
        Assert.Equal((3, header), (vm.Replays.Count, vm.SessionHeader));
        AssertQuiet(vm);
        rig.Start();
        Assert.Equal((3, header), (vm.Replays.Count, vm.SessionHeader));
        AssertQuiet(vm);
        rig.Close();
        Assert.Empty(rig.Words.Sessions());
    });

    /// <summary>Quit and started again while the same game runs on: every game counts once, in one session on file, also after the next start.</summary>
    [Fact]
    public Task A_restart_in_the_middle_of_a_session_counts_every_game_once() => Ui(() =>
    {
        var rig = new Rig();
        rig.Launch();
        _ = rig.Save("a");
        rig.Read("a", Played(20));
        rig.Clock = Now.AddMinutes(1);
        var vm = rig.Launch(); // the same process: Started stays
        Assert.Equal(("This session", 1), (vm.SessionHeader, vm.Replays.Count));
        rig.Clock = Now.AddMinutes(9);
        _ = rig.Save("b");
        rig.Read("b", DashboardFixture.Game(Now.AddMinutes(8), true));
        rig.Clock = Now.AddMinutes(10);
        rig.Close();
        rig.Summaries[^1].SetResult("Sum.");
        Rig.Pump();
        Assert.Equal((1, 1), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Equal(2, Assert.Single(rig.Words.Sessions()).Files.Count);
        vm = rig.Launch();
        Assert.Equal((true, false, 2, "Sum."), (vm.Restored, vm.LastSession, vm.Replays.Count, vm.SummaryTake));
        rig.Start();
        rig.Close();
        Assert.Single(rig.Words.Sessions());
        AssertQuiet(vm);
    });

    /// <summary>debriefs.json is broken: the last games are listed from the history, no summary is made up, and the next session is saved.</summary>
    [Theory, InlineData("{ broken"), InlineData("null"), InlineData("""{"Version":9}"""), InlineData("""{"Version":1,"Sessions":[null,{"Start":"2026-12-17T20:00:00","End":"2026-12-17T20:29:00"}]}""")]
    public Task Broken_words_on_file_leave_the_last_games_and_no_summary(string text) => Ui(() =>
    {
        var dir = Directory.CreateTempSubdirectory("cd-words").FullName;
        try
        {
            var path = Path.Combine(dir, "debriefs.json");
            File.WriteAllText(path, text);
            var history = GameHistory.InMemory();
            foreach (var m in new[] { 200, 20, 6 }) history.Add(Played(m), Now.ToUniversalTime());
            var started = (DateTime?)null;
            var clock = Now;
            var words = FileDebriefStore.Load("p", path);
            var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" }) { Clock = () => clock, GameStartedAt = () => started, History = history, Debriefs = words };
            vm.Refresh();
            vm.Restore();
            if (!text.Contains("Start")) Assert.Equal((2, "Last session"), (vm.Replays.Count, vm.SessionHeader));
            AssertQuiet(vm);
            var before = words.Sessions().Count;
            started = clock = Now.AddMinutes(1);
            vm.GameRunning = true;
            started = null;
            vm.GameRunning = false;
            AssertQuiet(vm);
            Assert.Equal(before, words.Sessions().Count);
        }
        finally { Directory.Delete(dir, true); }
    });
}
