using Avalonia.Headless;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Issue #4: the last session across a restart, a restart mid-session and a duplicate save, with a screenshot of every stage.</summary>
[Collection(HeadlessUi.Name)]
public class HistoryRestartsTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    const string SummaryText = "One win, two losses. Your losses had fewer double commits than usual, but you shot like the net owed you money. Set it up first.";

    static readonly (RocketLeagueMetrics Game, string Take)[] Tonight =
    [
        (DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: false, dc: 4, missed: 2),
            "Four double commits is two fewer than your usual loss. Still a loss. Down a goal, the second man waits."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 16, 0), win: true, dc: 6, goals: 2),
            "You won with six double commits, nearly double your usual win. Lucky. Call it early: mine or yours."),
        (DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false, dc: 5, missed: 6),
            "Six missed shots, your usual loss has two. Take the touch to set it up before you shoot."),
    ];

    sealed class Run(string dir)
    {
        public DateTime Clock = Now;
        public string History => Path.Combine(dir, "history.json");
        public string Debriefs => Path.Combine(dir, "debriefs.json");
        public readonly List<string> Asked = [];
        public int SessionAsks;
    }

    static Run NewRun()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cd-history-restarts", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var run = new Run(dir);
        var h = GameHistory.Load("me", run.History);
        foreach (var g in DashboardFixture.HistoryWithPast(Now).Games()) h.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        h.Save();
        return run;
    }

    /// <summary>The app as App.axaml.cs builds it on launch, on the run's files, fixture games and a fake coach.</summary>
    static MainViewModel Launch(Run run, bool running, bool key = true, DateTime? gameStartedAt = null,
        Func<string, RocketLeagueMetrics>? games = null, bool summaryFails = false, bool polled = true,
        Func<string, Task<RocketLeagueMetrics?>?>? analyze = null)
    {
        var vm = new MainViewModel(key ? new Settings { AiModel = "x", AiKeyProtected = "x" } : new Settings())
        {
            History = GameHistory.Load("me", run.History), Debriefs = FileDebriefStore.Load("me", run.Debriefs),
            Clock = () => run.Clock, PlaySessions = [new(Now.AddMinutes(-41), Now)], GameStartedAt = () => running ? gameStartedAt : null,
            Analyze = (p, _) => analyze?.Invoke(p) ?? Task.FromResult<RocketLeagueMetrics?>((games ?? Tonights)(p)),
            AskCoach = (g, _, _) => { run.Asked.Add(g.File); return Task.FromResult(Tonight.First(t => t.Game.File == g.File).Take); },
            AskSession = (_, _, _) => { run.SessionAsks++; return summaryFails ? Task.FromException<string>(new HttpRequestException("down")) : Task.FromResult(SummaryText); },
        };
        vm.Refresh();
        vm.Restore();
        if (polled) vm.GameRunning = running; // the watcher's first poll
        Dispatcher.UIThread.RunJobs();
        return vm;
    }

    /// <summary>A save by index ("0") or a game read again by its file name (the path of a game put back on the list).</summary>
    static RocketLeagueMetrics Tonights(string path) =>
        int.TryParse(path, out var i) ? Tonight[i].Game : Tonight.First(t => t.Game.File == Path.GetFileName(path)).Game;

    static void InCulture(string name, Action body)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new(name);
        try { body(); }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = null;
        }
    }

    static void Save(Run run, MainViewModel vm, string path, DateTime at)
    {
        run.Clock = at;
        var t = vm.OnReplaySaved(path);
        while (!t.IsCompleted) Dispatcher.UIThread.RunJobs();
        run.Clock = Now;
        vm.Refresh();
    }

    static void Close(MainViewModel vm)
    {
        vm.GameRunning = false;
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Tonight's three games played and the game closed, with or without a key.</summary>
    static Run PlayedTonight(bool key = true, bool summaryFails = false)
    {
        var run = NewRun();
        var vm = Launch(run, running: true, key: key, gameStartedAt: Now.AddMinutes(-41), summaryFails: summaryFails);
        for (var i = 0; i < 3; i++) Save(run, vm, i.ToString(), Dashboard.PlayedAt(Tonight[i].Game)!.Value);
        Close(vm);
        return run;
    }

    static readonly (string Size, double Width, bool Full)[] Sizes =
        [("960x680", 960, false), ("720x680", 720, false), ("960-full", 960, true), ("720-full", 720, true)];

    static void Shoot(MainViewModel vm, string name)
    {
        foreach (var (size, width, full) in Sizes)
        {
            var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"{name} {size}");
            var frame = w.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is { } dir)
            {
                Directory.CreateDirectory(dir);
                using var f = File.Create(Path.Combine(dir, $"{name}-{size}.png"));
                frame!.Save(f, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            w.Close();
        }
    }

    static Task Stage(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task Restart_brings_the_last_session_back() => Stage(() =>
    {
        var run = PlayedTonight();

        // 01: the same night, a minute after quitting and starting the app again.
        run.Clock = Now.AddMinutes(20);
        var same = Launch(run, running: false);
        Assert.True(same.Restored);
        Assert.Equal(3, same.Replays.Count);
        Assert.Equal(TakeState.Ready, same.SummaryState);
        Assert.Equal(SummaryText, same.SummaryTake);
        Assert.Equal(Tonight[2].Take, same.Replays[0].Take);
        Assert.All(same.Replays, r => { Assert.Equal(TakeState.Ready, r.TakeState); Assert.True(r.HasVs); });
        Assert.Equal([.. Tonight.Reverse().Select(t => t.Game.File)], same.Replays.Select(r => r.Game!.File));
        Assert.True(same.HasSummary);
        Assert.Equal("1 W · 2 L in 41 min", same.SummaryRecord); // played time from the play log
        Assert.Equal(("Tonight", "This session"), (same.When, same.SessionHeader));
        Assert.False(same.HeroSession); // John is back on his usual line
        Assert.IsType<TalkSummary>(same.Newest()); // said last, so no take under it still shows its verdict
        Assert.DoesNotContain(same.Talk.OfType<TalkTake>(), t => t.ShowsVerdict);
        Assert.Equal($"“{SummaryText}”", same.StripTake);
        Shoot(same, "restart-01-same-night");

        // 02: the next morning: time words move to "Last night".
        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var morning = Launch(run, running: false);
        Assert.Equal("Last night", morning.When);
        Assert.Equal("Last night's session", morning.SessionHeader);
        Shoot(morning, "restart-02-next-morning");

        // 03: three days later.
        run.Clock = Now.Date.AddDays(3).AddHours(18);
        var later = Launch(run, running: false);
        Assert.Equal("Thursday", later.When); // 2026-12-17
        Assert.Equal("Thursday's session", later.SessionHeader);
        Shoot(later, "restart-03-days-later");

        // 04: Rocket League starts again: the old session keeps its name, its summary goes.
        run.Clock = Now.Date.AddDays(1).AddHours(19);
        var again = Launch(run, running: false);
        again.GameRunning = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(again.Restored);
        Assert.Equal((3, "Last night's session"), (again.Replays.Count, again.SessionHeader));
        Assert.False(again.HasSummary);
        Shoot(again, "restart-04-game-starts-again");
    });

    [Fact]
    public Task Restart_without_a_summary_line() => Stage(() =>
    {
        // 05: no key that night: numbers come back, John's line can't.
        var run = PlayedTonight(key: false);
        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var vm = Launch(run, running: false, key: false);
        Assert.Equal(TakeState.NoKey, vm.SummaryState);
        Shoot(vm, "restart-05-no-key");

        // 06: the AI failed that night, a key is set now.
        var failed = PlayedTonight(summaryFails: true);
        failed.Clock = Now.Date.AddDays(1).AddHours(9);
        var vm2 = Launch(failed, running: false);
        Assert.Equal(TakeState.None, vm2.SummaryState);
        Assert.Equal("", vm2.StripTake);
        var asks = failed.SessionAsks;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(asks, failed.SessionAsks); // launch does not ask John again
        Shoot(vm2, "restart-06-summary-had-failed");
    });

    /// <summary>The app restarts while Rocket League keeps running: the session picks up from when the game started.</summary>
    [Fact]
    public Task Restart_mid_session_resumes_it() => Stage(() =>
    {
        var run = NewRun();
        var started = Now.AddMinutes(-41);
        var first = Launch(run, running: true, gameStartedAt: started);
        for (var i = 0; i < 2; i++) Save(run, first, i.ToString(), Dashboard.PlayedAt(Tonight[i].Game)!.Value);
        Shoot(first, "resume-01-two-games");

        run.Clock = Now.AddMinutes(-7);
        var back = Launch(run, running: true, gameStartedAt: started);
        Assert.Equal(2, back.Replays.Count);
        Assert.Equal(Tonight[1].Take, back.Replays[0].Take);
        Shoot(back, "resume-02-after-restart");

        Save(run, back, "2", Dashboard.PlayedAt(Tonight[2].Game)!.Value);
        Close(back);
        Assert.Equal(3, back.Summary!.Games);
        Shoot(back, "resume-03-closed");
    });

    /// <summary>Picking another player in Settings drops the old player's restored session and clears the debrief store.</summary>
    [Fact]
    public Task Player_pick_clears_the_debriefs() => Stage(() =>
    {
        var run = PlayedTonight();
        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var vm = Launch(run, running: false);
        Assert.True(vm.Restored);
        vm.History.SetPlayer("someone-else");
        vm.Debriefs.SetPlayer("someone-else");
        var t = vm.OnPlayerChanged();
        while (!t.IsCompleted) Dispatcher.UIThread.RunJobs();
        Assert.False(vm.Restored);
        Assert.Empty(vm.Replays);
        Assert.False(vm.HasSummary);
        Assert.Empty(FileDebriefStore.Load("someone-else", run.Debriefs).Sessions());
        Assert.Empty(FileDebriefStore.Load("me", run.Debriefs).Sessions()); // the file now belongs to the new player
    });

    /// <summary>The same match saved again under another name: one quiet line, no take, counted once.</summary>
    [Fact]
    public Task Duplicate_save_counts_once() => Stage(() =>
    {
        var run = NewRun();
        var copy = Tonight[0].Game with { File = "B1A2C3D4E5F60718293A4B5C6D7E8F90.replay", LengthSeconds = Tonight[0].Game.LengthSeconds + 3 };
        var vm = Launch(run, running: true, gameStartedAt: Now.AddMinutes(-41), games: p => p == "copy" ? copy : Tonight[int.Parse(p)].Game);
        Save(run, vm, "0", Dashboard.PlayedAt(Tonight[0].Game)!.Value);
        Save(run, vm, "1", Dashboard.PlayedAt(Tonight[1].Game)!.Value);
        Save(run, vm, "copy", Now.AddMinutes(-2));
        Assert.True(vm.Replays[0].Duplicate);
        Assert.Equal(2, run.Asked.Count);
        Assert.Equal("Saved twice", vm.Replays[0].Title);
        Assert.Equal("Same match as your 20:07 loss. Counted once.", vm.Replays[0].Details);
        Assert.Null(vm.Replays[0].Game);
        Assert.StartsWith("2 replays this session", vm.Status);
        Assert.Equal(vm.Replays[1], vm.Latest);
        Shoot(vm, "duplicate-01-saved-twice");

        Close(vm);
        Assert.Equal((1, 1), (vm.Summary!.Wins, vm.Summary.Losses));
        Shoot(vm, "duplicate-02-closed");
    });

    /// <summary>
    /// Card times and the "Saved twice" line read the same on any machine: an English weekday (Polish gives "czw."),
    /// and a colon in the time (Finnish gives "20.07").
    /// </summary>
    [Theory]
    [InlineData("pl-PL")]
    [InlineData("fi-FI")]
    public Task Times_and_weekdays_do_not_follow_the_machine_culture(string culture) => Stage(() => InCulture(culture, () =>
    {
        var run = NewRun();
        var copy = Tonight[0].Game with { File = "B1A2C3D4E5F60718293A4B5C6D7E8F90.replay" };
        var vm = Launch(run, running: true, gameStartedAt: Now.AddMinutes(-41), games: p => p == "copy" ? copy : Tonights(p));
        Save(run, vm, "0", Dashboard.PlayedAt(Tonight[0].Game)!.Value);
        Assert.Equal("20:07", vm.Replays[0].Time);

        var resumed = Launch(run, running: true, gameStartedAt: Now.AddMinutes(-41)); // put back on the list after a restart
        Assert.Equal("20:07", resumed.Replays[0].Time);

        run.Clock = Now.Date.AddDays(1).AddHours(19);
        var t = vm.OnReplaySaved("copy");
        while (!t.IsCompleted) Dispatcher.UIThread.RunJobs();
        Assert.Equal("Same match as your Thu 20:07 loss. Counted once.", vm.Replays[0].Details);

        run.Clock = Now;
        var today = Launch(run, running: true, games: p => p == "copy" ? copy with { File = "C0PY.replay" } : Tonights(p));
        Save(run, today, "0", Dashboard.PlayedAt(Tonight[0].Game)!.Value);
        Save(run, today, "copy", Now);
        Assert.Equal("Same match as your 20:07 loss. Counted once.", today.Replays[0].Details);
    }));

    /// <summary>
    /// The app restarts mid-session and a game was played while it was closed: the startup scan reads that replay after the
    /// session resumed, and the game joins the list in its place and the summary at close.
    /// </summary>
    [Fact]
    public Task Restart_mid_session_picks_up_games_played_while_the_app_was_closed() => Stage(() =>
    {
        var run = NewRun();
        var started = Now.AddMinutes(-41);
        var first = Launch(run, running: true, gameStartedAt: started);
        Save(run, first, "0", Dashboard.PlayedAt(Tonight[0].Game)!.Value);

        run.Clock = Now.AddMinutes(-7);
        var back = Launch(run, running: true, gameStartedAt: started);
        Assert.Single(back.Replays); // game 1's replay is not read yet
        // What App.BackfillAsync does when its scan lands: add to the history, save, then Landed() on the UI thread.
        back.History.Add(Tonight[1].Game, Dashboard.PlayedAt(Tonight[1].Game)!.Value.ToUniversalTime());
        back.History.Save();
        back.Refresh();
        back.CatchUp();
        Assert.Equal([Tonight[1].Game.File, Tonight[0].Game.File], back.Replays.Select(r => r.Game!.File));
        Assert.Equal(back.Replays[0], back.Latest);
        back.CatchUp(); // a second landing adds nothing twice
        Assert.Equal(2, back.Replays.Count);

        Save(run, back, "2", Dashboard.PlayedAt(Tonight[2].Game)!.Value);
        Close(back);
        Assert.Equal(3, back.Summary!.Games);
        Assert.Equal([.. Tonight.Reverse().Select(t => t.Game.File)], back.Replays.Select(r => r.Game!.File));
    });

    /// <summary>Launching with Rocket League already running starts its session at once: the last one's games stay, named as such, without its summary.</summary>
    [Fact]
    public Task Launch_with_the_game_running_lists_the_last_session_until_a_game_is_saved() => Stage(() =>
    {
        var run = PlayedTonight();
        run.Clock = Now.Date.AddDays(1).AddHours(19).AddMinutes(5);
        var vm = Launch(run, running: true, gameStartedAt: Now.Date.AddDays(1).AddHours(19), polled: false);
        Assert.True(vm.GameRunning);
        Assert.False(vm.Restored);
        Assert.Equal([.. Tonight.Reverse().Select(t => t.Game.File)], vm.Replays.Select(r => r.Game!.File));
        Assert.False(vm.HasSummary);
        Assert.Null(vm.Latest);
        Assert.Equal("Last night's session", vm.SessionHeader);

        // The startup scan finds a game of this session that was saved while the app was closed.
        var game = DashboardFixture.Game(run.Clock.AddMinutes(-2), win: true, dc: 1);
        vm.History.Add(game, run.Clock.ToUniversalTime());
        vm.CatchUp();
        Assert.Equal(game.File, Assert.Single(vm.Replays).Game!.File);
        Assert.Equal((vm.Replays[0], "This session"), (vm.Latest, vm.SessionHeader));
    });

    /// <summary>Rocket League starts while the restored session is on screen: its games stay, and a card that was open stays open.</summary>
    [Fact]
    public Task The_game_starts_after_a_launch() => Stage(() =>
    {
        var run = PlayedTonight();
        var vm = Launch(run, running: false);
        vm.Replays[0].ConcededOpen = true;
        var cards = vm.Replays.ToList();
        vm.GameRunning = true;
        Assert.Equal(cards, vm.Replays);
        Assert.Equal((false, false, "Last session"), (vm.Restored, vm.HasSummary, vm.SessionHeader));
        Assert.True(vm.Replays[0].ConcededOpen);

        // Another player is picked: these are the old player's games, not this session's to read again.
        vm.History.SetPlayer("someone-else");
        vm.Debriefs.SetPlayer("someone-else");
        _ = vm.OnPlayerChanged();
        Assert.Empty(vm.Replays);
        Assert.Equal("This session", vm.SessionHeader);
    });

    /// <summary>A player pick during a resumed session reads its games again for the new player instead of dropping them.</summary>
    [Fact]
    public Task Player_pick_during_a_resumed_session_reads_its_games_again() => Stage(() =>
    {
        var run = NewRun();
        var started = Now.AddMinutes(-41);
        var first = Launch(run, running: true, gameStartedAt: started);
        for (var i = 0; i < 2; i++) Save(run, first, i.ToString(), Dashboard.PlayedAt(Tonight[i].Game)!.Value);

        run.Clock = Now.AddMinutes(-7);
        var back = Launch(run, running: true, gameStartedAt: started);
        Assert.All(back.Replays, r => Assert.NotNull(r.Path));
        back.History.SetPlayer("someone-else");
        back.Debriefs.SetPlayer("someone-else");
        var t = back.OnPlayerChanged();
        while (!t.IsCompleted) Dispatcher.UIThread.RunJobs();
        for (var spins = 0; spins < 200 && back.Replays.Any(r => r.Game is null); spins++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.Equal([Tonight[1].Game.File, Tonight[0].Game.File], back.Replays.Select(r => r.Game?.File));
    });

    /// <summary>A corrupt debriefs.json loads empty: the games are still listed, without words or a summary, and history.json is untouched.</summary>
    [Fact]
    public Task Corrupt_debriefs_file_loses_nothing_else() => Stage(() =>
    {
        var run = PlayedTonight();
        var history = File.ReadAllText(run.History);
        File.WriteAllText(run.Debriefs, "{ not json");
        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var vm = Launch(run, running: false);
        Assert.Equal((false, 3, null), (vm.Restored, vm.Replays.Count, vm.Summary));
        Assert.All(vm.Replays, r => Assert.Equal("", r.Take));
        Assert.True(vm.HasGames);
        Assert.Equal(history, File.ReadAllText(run.History));
    });

    /// <summary>
    /// John's animated state agrees with the restored session: within the take's hold he is still on his newest take (the
    /// line in the conversation, his face in the header and tray), later he is back on the couch, never stuck taking notes.
    /// </summary>
    [Fact]
    public Task Restart_keeps_John_in_step_with_the_restored_session() => Stage(() =>
    {
        var run = PlayedTonight();

        run.Clock = Now.AddMinutes(20);
        var same = Launch(run, running: false);
        Assert.True(same.Restored);
        Assert.Equal([Tonight[2].Take, SummaryText], same.Talk.TakeLast(2).Select(t => t.Text)); // the 20:24 loss's take, then the evening
        Assert.Equal(JohnState.Roasting, same.JohnState);
        Assert.Equal("loss", same.JohnReaction);
        Assert.Equal("unimpressed", same.HeroPose);
        Assert.Equal("John is on the couch until Rocket League starts.", same.Status);

        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var morning = Launch(run, running: false);
        Assert.True(morning.Restored);
        Assert.Equal((JohnState.Idle, (string?)null), (morning.JohnState, morning.JohnReaction));
        Assert.Equal(morning.Coach, Assert.IsType<TalkNow>(morning.Newest()).Text); // his usual line, the summary waits in the strip
        Assert.Equal(morning.Mood.ToString().ToLowerInvariant(), morning.HeroPose);
        Assert.Equal("John is on the couch until Rocket League starts.", morning.Status);
        Assert.True(morning.HasStripTake);
    });

    /// <summary>
    /// The last replay is still being read when the game closes: John takes notes (header, note and status agree), the summary
    /// waits for it and then counts all three games, and a restart brings that whole session back with John off the notepad.
    /// </summary>
    [Fact]
    public Task A_replay_read_after_the_game_closed_joins_the_summary_and_comes_back_after_a_restart() => Stage(() =>
    {
        var run = NewRun();
        var last = new TaskCompletionSource<RocketLeagueMetrics?>();
        var vm = Launch(run, running: true, gameStartedAt: Now.AddMinutes(-41), analyze: p => p == "2" ? last.Task : null);
        for (var i = 0; i < 2; i++) Save(run, vm, i.ToString(), Dashboard.PlayedAt(Tonight[i].Game)!.Value);

        run.Clock = Dashboard.PlayedAt(Tonight[2].Game)!.Value;
        var reading = vm.OnReplaySaved("2");
        Dispatcher.UIThread.RunJobs();
        Close(vm);
        Assert.Equal(JohnState.Notes, vm.JohnState);
        Assert.Equal("notes", vm.JohnReaction);
        Assert.Equal("John is taking notes.", vm.Status);
        Assert.Equal(TakeState.Pending, vm.SummaryState); // waits for the last game

        last.SetResult(Tonight[2].Game);
        while (!reading.IsCompleted) Dispatcher.UIThread.RunJobs();
        for (var spins = 0; spins < 200 && vm.SummaryState != TakeState.Ready; spins++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.Equal(TakeState.Ready, vm.SummaryState);
        Assert.Equal(3, vm.Summary!.Games);
        Assert.Equal(1, run.SessionAsks); // asked once, about every game
        Assert.NotEqual(JohnState.Notes, vm.JohnState);
        Assert.Equal("John is on the couch until Rocket League starts.", vm.Status);

        run.Clock = Now.Date.AddDays(1).AddHours(9);
        var back = Launch(run, running: false);
        Assert.True(back.Restored);
        Assert.Equal([.. Tonight.Reverse().Select(t => t.Game.File)], back.Replays.Select(r => r.Game!.File));
        Assert.Equal(Tonight[2].Take, back.Replays[0].Take);
        Assert.All(back.Replays, r => Assert.False(r.Reading));
        Assert.Equal($"“{SummaryText}”", back.StripTake);
        Assert.Equal(JohnState.Idle, back.JohnState);
        Assert.Equal("John is on the couch until Rocket League starts.", back.Status);
    });

    /// <summary>A match saved twice after the game closed puts the notepad away: nothing is left to read or ask.</summary>
    [Fact]
    public Task A_match_saved_twice_after_the_game_closed_does_not_leave_John_taking_notes() => Stage(() =>
    {
        var run = PlayedTonight();
        run.Clock = Now.AddMinutes(20);
        var copy = Tonight[2].Game with { File = "C2A3B4D5E6F708192A3B4C5D6E7F8091.replay", LengthSeconds = Tonight[2].Game.LengthSeconds + 3 };
        var vm = Launch(run, running: false, games: p => p == "again" ? copy : Tonights(p));
        Save(run, vm, "again", Now.AddMinutes(20));
        Assert.True(vm.Replays[0].Duplicate);
        Assert.False(vm.Replays[0].Reading);
        Assert.NotEqual(JohnState.Notes, vm.JohnState);
        Assert.Equal("John is on the couch until Rocket League starts.", vm.Status);
    });

    /// <summary>
    /// The scan and a live replay save at the same time: neither save may fail on the other's temp file, nor put an older text
    /// over a newer one. Whatever was added before a save is on disk after it.
    /// </summary>
    [Fact]
    public void Saves_at_the_same_time_lose_nothing()
    {
        var dir = Directory.CreateTempSubdirectory("cd-saves").FullName;
        try
        {
            var path = Path.Combine(dir, "history.json");
            var h = GameHistory.Load("epic:k", path);
            const int threads = 4;
            for (var round = 0; round < 15; round++)
            {
                using var together = new Barrier(threads);
                var missing = new System.Collections.Concurrent.ConcurrentBag<string>();
                var savers = Enumerable.Range(0, threads).Select(i => new Thread(() =>
                {
                    var file = $"{round}-{i}.replay";
                    together.SignalAndWait();
                    h.Skip(file); // after the start, so another thread's save may not hold it yet
                    h.Save();
                    together.SignalAndWait(); // all four are done, so nobody reads while another writes
                    if (!GameHistory.Load("epic:k", path).Knows(file)) missing.Add(file);
                })).ToList();
                savers.ForEach(t => t.Start());
                savers.ForEach(t => t.Join());
                Assert.Empty(missing);
            }
            Assert.Equal(["history.json"], Directory.GetFiles(dir).Select(Path.GetFileName));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
