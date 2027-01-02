using System.Diagnostics;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.GoalFixture;

namespace CouchDebrief.Tests;

/// <summary>Games saved before the counting changed are read again once: nothing is lost, and a goal compares like with like.</summary>
[Collection(HeadlessUi.Name)]
public sealed class RecountTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("cd-recount").FullName;
    string Replays => Path.Combine(_dir, "replays");
    string Json => Path.Combine(_dir, "history.json");
    public RecountTests() => Directory.CreateDirectory(Replays);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>The game as it was saved before: 2 double commits too many, those after goals, and nothing on each goal against.</summary>
    static RocketLeagueMetrics Old(RocketLeagueMetrics g) => g with
    {
        Counting = 0, ConcededMoments = null, Overtime = null,
        Players = g.Players.ToDictionary(p => p.Key, p => p.Key != g.Me ? p.Value
            : new Dictionary<string, double>(p.Value) { ["double_commits"] = p.Value["double_commits"] + 2 }),
    };
    static double Commits(RocketLeagueMetrics g) => g.Players[g.Me]["double_commits"];

    /// <summary>A saved history of old-counted games, each with a replay on disk; and what reading a replay gives now.</summary>
    (GameHistory History, Dictionary<string, RocketLeagueMetrics> Now) Saved(IReadOnlyList<RocketLeagueMetrics> games)
    {
        var h = GameHistory.Load("epic:k", Json);
        h.SetPlayer("epic:k");
        Add(h, games.Select(Old));
        h.Save();
        foreach (var g in games) File.WriteAllText(Path.Combine(Replays, g.File), "");
        return (GameHistory.Load("epic:k", Json), games.ToDictionary(g => g.File));
    }

    int _reads;
    Task Recount(GameHistory h, Dictionary<string, RocketLeagueMetrics> now, string? corrupt = null, int stopAfter = int.MaxValue, CancellationTokenSource? stop = null) =>
        h.RecountAsync(Replays, (path, _) =>
        {
            if (++_reads > stopAfter) stop!.Cancel();
            var file = Path.GetFileName(path);
            return file == corrupt ? throw new InvalidOperationException("broken") : Task.FromResult<RocketLeagueMetrics?>(now[file]);
        }, () => { }, stop?.Token ?? default);

    static IReadOnlyList<RocketLeagueMetrics> Games(int n) => Before(n).AllGames();

    [Fact]
    public async Task Every_replay_on_disk_is_read_again_once_and_the_old_file_is_kept()
    {
        var (h, now) = Saved(Games(25));
        var before = File.ReadAllText(Json);
        await Recount(h, now);
        Assert.Equal(before, File.ReadAllText(h.BackupPath!));

        var next = GameHistory.Load("epic:k", Json); // the next start
        Assert.Equal(now.Values.Select(Commits).Order(), next.AllGames().Select(Commits).Order());
        await Recount(next, now);
        Assert.Equal(25, _reads);
    }

    /// <summary>Games counted right but stored before overtime was: their replays are read once more, and only once.</summary>
    [Fact]
    public async Task A_stored_game_that_does_not_know_about_overtime_is_read_once()
    {
        var games = Games(12);
        var h = GameHistory.Load("epic:k", Json);
        h.SetPlayer("epic:k");
        Add(h, games.Select((g, i) => i < 4 ? g with { Overtime = null } : g));
        h.Save();
        foreach (var g in games) File.WriteAllText(Path.Combine(Replays, g.File), "");
        var now = games.ToDictionary(g => g.File, g => g with { Overtime = true });
        for (var i = 0; i < 2; i++)
        {
            await Recount(h, now);
            Assert.Equal((4, 4, 0), (_reads, h.AllGames().Count(g => g.Overtime == true), h.AllGames().Count(g => g.Overtime is null)));
            h = GameHistory.Load("epic:k", Json);
        }
    }

    [Fact]
    public async Task A_missing_and_a_corrupt_replay_keep_their_old_game()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        File.Delete(Path.Combine(Replays, games[0].File));
        await Recount(h, now, corrupt: games[1].File);
        var next = GameHistory.Load("epic:k", Json);
        Assert.Equal(12, next.AllGames().Count);
        Assert.Equal([games[0].File, games[1].File], next.AllGames().Where(g => g.Counting == 0).Select(g => g.File));
        Assert.Equal(Commits(games[1]) + 2, Commits(next.AllGames()[1]));
        _reads = 0;
        await Recount(next, now, corrupt: games[1].File);
        await Recount(next, now, corrupt: games[1].File);
        Assert.Equal(1, _reads); // the corrupt one is tried once per start, not at every scan
    }

    [Fact]
    public async Task Closed_in_the_middle_it_goes_on_from_the_last_save_and_keeps_the_first_copy()
    {
        var (h, now) = Saved(Games(25));
        var before = File.ReadAllText(Json);
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Recount(h, now, stopAfter: 14, stop: stop));

        var next = GameHistory.Load("epic:k", Json);
        Assert.Equal((25, 10), (next.AllGames().Count, next.AllGames().Count(g => g.Counting == 1)));
        _reads = 0;
        await Recount(next, now);
        Assert.Equal((15, 25), (_reads, next.AllGames().Count(g => g.Counting == 1)));
        Assert.Equal(before, File.ReadAllText(next.BackupPath!));
    }

    [Fact]
    public async Task Two_runs_at_once_lose_nothing_and_keep_the_file_as_it_was()
    {
        var (h, now) = Saved(Games(25));
        var before = File.ReadAllText(Json);
        Task Run() => Task.Run(() => h.RecountAsync(Replays, async (path, _) => { await Task.Yield(); return now[Path.GetFileName(path)]; }, () => { }, default));
        await Task.WhenAll(Run(), Run());
        var next = GameHistory.Load("epic:k", Json);
        Assert.Equal(now.Values.Select(Commits).Order(), next.AllGames().Select(Commits).Order());
        Assert.Equal(before, File.ReadAllText(h.BackupPath!));
    }

    /// <summary>The folder was empty or another one at first, or changed in the middle: a later scan that has the replays goes on.</summary>
    [Fact]
    public async Task Replays_that_were_not_in_the_folder_are_read_when_they_are()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        string Move(string from, string to, IEnumerable<RocketLeagueMetrics> which)
        {
            Directory.CreateDirectory(to);
            foreach (var g in which) File.Move(Path.Combine(from, g.File), Path.Combine(to, g.File));
            return to;
        }
        var away = Move(Replays, Path.Combine(_dir, "away"), games);
        await Recount(h, now);
        Assert.Equal((0, 0), (_reads, h.AllGames().Count(g => g.Counting == 1)));
        Move(away, Replays, games.Take(5));
        await Recount(h, now, corrupt: games[0].File);
        Assert.Equal((5, 4), (_reads, h.AllGames().Count(g => g.Counting == 1)));
        Move(away, Replays, games.Skip(5));
        await Recount(h, now, corrupt: games[0].File);
        Assert.Equal((12, 11), (_reads, h.AllGames().Count(g => g.Counting == 1))); // the corrupt one was read once
    }

    /// <summary>A car on the field only between a goal and the next kickoff has no row any more; the replay is still that game's.</summary>
    [Fact]
    public async Task A_player_seen_only_after_a_goal_does_not_make_it_another_match()
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Player(3, "opp", 1).Player(4, "late", 1)
            .Ball(0, 0).Car(1, 0, -2000).Car(2, 500, 0).Car(3, 0, 4000).Frame(0, delta: 0).Ball(0, 500);
        for (var i = 1; i <= 40; i++) r.Frame(i * 0.5, 0.5);
        var json = r.Goal(1).Frame(20.5, 0.5).Ball(0, -5200).Car(4, 0, 3000).Frame(21, 0.5).Frame(21.5, 0.5).Gone(4).Frame(22, 0.5)
            .Ball(0, 0).Frame(23, 0.5).Ball(0, 500).Frame(23.5, 0.5).Frame(24, 0.5).Build();
        var was = ReplayAnalyzer.Analyze(json, "f.replay", FakeReplay.Me, likeTheScript: true)!;
        var now = ReplayAnalyzer.Analyze(json, "f.replay", FakeReplay.Me)!;
        Assert.Equal(["late"], was.Players.Keys.Except(now.Players.Keys));
        Assert.True(ReplaySet.SameMatch(was, now) && ReplaySet.SameMatch(now, was)); // also when one is a second copy: still counted once

        RocketLeagueMetrics With(RocketLeagueMetrics g, params string[] names) => g with { Players = names.ToDictionary(n => n, _ => g.Players["me"]) };
        Assert.False(ReplaySet.SameMatch(was, With(now, "me", "mate", "other")));                 // somebody else played
        Assert.False(ReplaySet.SameMatch(now, With(now, "me", "mate")));                          // counted alike: exactly the same players
        Assert.False(ReplaySet.SameMatch(With(was, "me", "mate"), now));                          // the new counting never adds one
        Assert.False(ReplaySet.SameMatch(was, now with { Score = "7-0" }));

        async Task<RocketLeagueMetrics> After(RocketLeagueMetrics read)
        {
            var h = GameHistory.InMemory();
            h.Add(was, DateTime.UtcNow);
            File.WriteAllText(Path.Combine(Replays, was.File), "");
            await h.RecountAsync(Replays, (_, _) => Task.FromResult<RocketLeagueMetrics?>(read), () => { }, default);
            return Assert.Single(h.Games(was.TeamSize ?? 2));
        }
        Assert.Same(now, await After(now));
        Assert.Same(was, await After(With(now, "mate", "opp"))); // without you in it the game would be gone from every list
    }

    [Fact]
    public async Task A_live_read_and_its_save_meanwhile_are_kept()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        var live = GoalGame(Story.Improved, 14) with { PlayerId = "epic:k" };
        await h.RecountAsync(Replays, async (path, _) =>
        {
            if (++_reads == 3) await Task.Run(() => { h.Add(live, DateTime.UtcNow); h.Save(); });
            return now[Path.GetFileName(path)];
        }, () => { }, default);
        var next = GameHistory.Load("epic:k", Json);
        Assert.Equal(13, next.AllGames().Count);
        Assert.All(next.AllGames(), g => Assert.Equal(1, g.Counting));
    }

    [Fact]
    public async Task Without_a_copy_nothing_changes()
    {
        var (h, now) = Saved(Games(3));
        Directory.CreateDirectory(h.BackupPath + ".tmp"); // the copy cannot be written
        await Recount(h, now);
        Assert.Equal(0, _reads);
        Assert.All(h.AllGames(), g => Assert.Equal(0, g.Counting));
    }

    [Fact]
    public async Task Replays_that_failed_for_a_moment_are_read_at_the_next_start()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        h.Add(GoalGame(Story.Improved, 14), DateTime.UtcNow); // one game counted the new way is there already
        await h.RecountAsync(Replays, (path, _) => ++_reads == 4 ? Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)])
            : throw new InvalidOperationException("busy"), () => { }, default);
        Assert.Equal((13, 2), (h.AllGames().Count, h.AllGames().Count(g => g.Counting == 1)));
        var next = GameHistory.Load("epic:k", Json);
        await Recount(next, now);
        Assert.Equal(13, next.AllGames().Count(g => g.Counting == 1));
    }

    [Fact]
    public async Task A_folder_that_goes_away_in_the_middle_is_read_when_it_is_back()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        var away = Path.Combine(_dir, "away");
        await h.RecountAsync(Replays, (path, _) =>
        {
            if (++_reads == 4) Directory.Move(Replays, away);
            return _reads < 4 ? Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]) : throw new FileNotFoundException(path);
        }, () => { }, default);
        Assert.Equal(3, h.AllGames().Count(g => g.Counting == 1));
        Directory.Move(away, Replays);
        await Recount(h, now); // the same app run
        Assert.Equal(12, h.AllGames().Count(g => g.Counting == 1));
    }

    /// <summary>With enough games counted alike, one with old numbers does not move the usual.</summary>
    [Fact]
    public void The_usual_is_from_games_counted_the_same_way()
    {
        var game = Game(Now, false, 3);
        var alike = Enumerable.Range(1, 5).Select(i => Game(Now.AddDays(-i), false, 3)).ToList();
        var old = Enumerable.Range(6, 5).Select(i => Old(Game(Now.AddDays(-i), false, 20))).ToList();
        double Usual(IEnumerable<RocketLeagueMetrics> h) => Baseline.Compare(game, [.. h]).Stats.First(s => s.Key == "double_commits").Usual!.Value;
        Assert.Equal(3, Usual([.. old, .. alike]));
        Assert.True(Usual([.. old, .. alike.Take(4)]) > 3); // too few alike: all of them, as before
    }

    /// <summary>What a card opens: where you were at each goal against. Games from before the app kept it get it from their replay.</summary>
    [Fact]
    public async Task Saved_games_get_their_goals_against()
    {
        List<RocketLeagueMetrics> games = [.. Games(3).Select(g => g with { Score = "1-4", Result = "L", ConcededMoments = ConcededTests.Four, Conceded = [] })];
        var (h, now) = Saved(games);
        Assert.All(h.AllGames(), g => Assert.Empty(ConcededNotes.Moments(g)));
        File.Delete(Path.Combine(Replays, games[0].File));
        await Recount(h, now);
        var next = GameHistory.Load("epic:k", Json).AllGames();
        Assert.Null(next[0].ConcededMoments);
        Assert.All(next.Skip(1), g => Assert.Equal(ConcededTests.Four, g.ConcededMoments!));
    }

    /// <summary>Games read just before "Show me" have goals without a start frame: their replays are read once more.</summary>
    [Fact]
    public async Task Goals_without_a_start_frame_get_one()
    {
        var games = Games(4);
        var h = GameHistory.Load("epic:k", Json);
        h.SetPlayer("epic:k");
        Add(h, games.Take(3).Select(g => Lost(g, null)));
        Add(h, games.Skip(3)); // no goal against: nothing to add
        h.Save();
        foreach (var g in games) File.WriteAllText(Path.Combine(Replays, g.File), "");
        var now = games.ToDictionary(g => g.File, g => Lost(g, 1000) with { MatchGuid = "r" });
        for (var i = 0; i < 2; i++) // the second time there is nothing left
        {
            await Recount(h, now);
            Assert.Equal((3, 3), (_reads, h.AllGames().Count(g => g is { MatchGuid: "r" } && g.ConcededMoments!.All(m => m.StartFrame == 1000))));
            h = GameHistory.Load("epic:k", Json);
        }
    }
    static RocketLeagueMetrics Lost(RocketLeagueMetrics g, int? frame) =>
        g with { Score = "1-4", Result = "L", Conceded = [], ConcededMoments = [.. ConcededTests.Four.Select(m => m with { StartFrame = frame })] };

    // ---- While Rocket League runs, no game is read again ----

    /// <summary>The app's own scan with only the parser faked, on the UI thread; the test says when the game runs.</summary>
    sealed class Launch
    {
        public readonly CouchDebrief.App.App App = new();
        public readonly MainViewModel Vm;
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Reads = [];
        public Func<string, Task> OnRead = _ => Task.CompletedTask;
        public int Verdicts;
        readonly string _folder;

        public Launch(string folder, GameHistory h, Dictionary<string, RocketLeagueMetrics> now, bool running, Goal? goal = null)
        {
            _folder = folder;
            var store = GoalStore.InMemory();
            store.Save(goal);
            App._vm = Vm = new MainViewModel(new Settings { PlayerId = "epic:k", AiModel = "x", AiKeyProtected = "x", Unread = true })
            {
                History = h, SavedGoal = store, Clock = () => Now, GameStartedAt = DashboardFixture.Started(Now.AddMinutes(-10)), Rescan = App.Scan, Analyze = (path, ct) => Task.Run(() => App.AnalyzeAsync(path, ct), ct),
                AskCoach = (_, _, _) => Task.FromResult("Call it."), AskGoal = (_, _) => { Verdicts++; return Task.FromResult("Good."); },
            };
            Vm.Refresh();
            Vm.GameRunning = running;
            App.CanRead = () => true;
            App.ReadReplay = async (path, _, _) =>
            {
                var file = Path.GetFileName(path);
                Reads.Enqueue(file);
                await OnRead(file);
                return now[file];
            };
            App._watched = (new GameDefinition("Rocket League", "RocketLeague", folder, "*.replay"), default);
            App.Scan();
            Settle();
        }

        /// <summary>A scan can start the next one from what it posted, so it must stay quiet for a moment.</summary>
        public void Settle()
        {
            var quiet = Stopwatch.StartNew();
            for (var since = Stopwatch.StartNew(); quiet.ElapsedMilliseconds < 150; Thread.Sleep(5))
            {
                Assert.True(since.Elapsed < TimeSpan.FromMinutes(1));
                Dispatcher.UIThread.RunJobs();
                if (!App._backfill.IsCompleted) quiet.Restart();
            }
        }

        public Task Save(RocketLeagueMetrics g)
        {
            var path = Path.Combine(_folder, g.File);
            File.WriteAllText(path, "");
            return Vm.OnReplaySaved(path);
        }
    }

    static Task Ui(Action test) => ScreenshotTests.Session.Dispatch(test, CancellationToken.None);

    /// <summary>The app starts with the game running, with games counted the old way, without start frames or without a word on overtime: they wait for it to close.</summary>
    [Theory, InlineData("counting"), InlineData("frames"), InlineData("overtime")]
    public Task With_the_game_running_old_games_wait_until_it_closes(string missing) => Ui(() =>
    {
        List<RocketLeagueMetrics> games = [.. Games(12).Select(g => Lost(g, 1000))];
        var (h, now) = Saved(games);
        if (missing != "counting")
        {
            h = GameHistory.InMemory();
            h.SetPlayer("epic:k");
            Add(h, games.Select(g => missing == "frames" ? Lost(g, null) : g with { Overtime = null }));
        }
        bool Right() => h.AllGames().All(g => g.Counting == 1 && g.Overtime == false && g.ConcededMoments!.All(m => m.StartFrame == 1000));
        var live = Lost(GoalGame(Story.Improved, 14), 1000);
        now[live.File] = live;

        var app = new Launch(Replays, h, now, running: true);
        Assert.Empty(app.Reads);
        Assert.Equal((true, null), (app.Vm.HistoryRead, app.Vm.Scan)); // nothing else waits
        _ = app.Save(live);
        app.Settle();
        Assert.Equal([live.File], app.Reads); // this session's replay is read as always, once

        app.Vm.GameRunning = false;
        Assert.Equal(1, app.Vm.Summary!.Games); // the summary does not wait
        app.Settle();
        Assert.Equal((13, 13, true, true), (app.Reads.Count, app.Reads.Distinct().Count(), Right(), app.Vm.HistoryRead));

        app.Vm.GameRunning = true;
        app.Vm.GameRunning = false;
        app.Settle();
        Assert.Equal(13, app.Reads.Count); // done for good
    });

    /// <summary>The game starts during the third read, later closes and starts again at once, and then closes for good.</summary>
    [Fact]
    public Task A_game_that_starts_in_the_middle_stops_it_and_every_replay_is_read_once() => Ui(() =>
    {
        var (h, now) = Saved(Games(25));
        var gate = new TaskCompletionSource();
        var app = new Launch(Replays, h, now, running: true);
        var vm = app.Vm;
        app.OnRead = _ => app.Reads.Count == 3 ? gate.Task : Task.CompletedTask;
        void Until(Func<bool> done)
        {
            for (var since = Stopwatch.StartNew(); !done() && since.Elapsed < TimeSpan.FromMinutes(1); Thread.Sleep(5)) Dispatcher.UIThread.RunJobs();
            Assert.True(done());
        }

        vm.GameRunning = false;
        Until(() => app.Reads.Count == 3);
        vm.GameRunning = true;
        gate.SetResult();
        app.Settle();
        Assert.Equal((3, 3, true), (app.Reads.Count, h.AllGames().Count(g => g.Counting == 1), vm.HistoryRead));
        Assert.Equal(3, GameHistory.Load("epic:k", Json).AllGames().Count(g => g.Counting == 1)); // kept, should the app close now

        // Closed and started again before the scan gets anywhere, then the other way round: closed before the stopped one has ended.
        vm.GameRunning = false;
        vm.GameRunning = true;
        app.Settle();
        Assert.InRange(app.Reads.Count, 3, 4);
        vm.GameRunning = false;
        vm.GameRunning = true;
        vm.GameRunning = false;
        app.Settle();
        Assert.Equal((25, 25), (app.Reads.Count, app.Reads.Distinct().Count()));
        Assert.All(h.AllGames(), g => Assert.Equal(1, g.Counting));
    });

    /// <summary>
    /// A goal from before the change gets its 15th game while the game runs, the last read still going when it closes: one verdict, after the
    /// re-read, from the new numbers. A goal that has nothing to do with old numbers gets its verdict at once.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task Only_a_goal_that_needs_the_old_games_waits_for_them(bool needs) => Ui(() =>
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played.Take(needs ? 14 : 0)]);
        now[played[14].File] = played[14];
        var goal = OldGoal(before, played.Take(14));
        if (!needs)
        {
            Add(h, played.Take(14));
            goal = goal with { Counting = 1, Baseline = [.. before.TakeLast(30).Select(NewOf)], Games = [.. played.Take(14).Select(NewOf)] };
        }
        var app = new Launch(Replays, h, now, running: true, goal);
        var gate = new TaskCompletionSource();
        app.OnRead = file => file == played[14].File ? gate.Task : Task.CompletedTask;
        _ = app.Save(played[14]);
        if (!needs) gate.SetResult();
        app.Settle();
        var vm = app.Vm;
        if (!needs)
        {
            Assert.Equal((GoalStage.Verdict, GoalResult.Improved, 1, 1), (vm.GoalStage, vm.SavedGoal.Goal!.Result, app.Verdicts, app.Reads.Count));
            return;
        }
        Assert.Equal((GoalStage.Running, "14 of 15 games"), (vm.GoalStage, vm.GoalCount));
        vm.GameRunning = false;
        app.Settle();
        Assert.Single(app.Reads); // the last replay first
        vm.GameRunning = true;
        gate.SetResult();
        app.Settle();
        Assert.Equal((GoalStage.Running, "15 of 15 games", 0), (vm.GoalStage, vm.GoalCount, app.Verdicts));
        // Old and new numbers side by side: nothing is compared, and nobody is sent back to play for it.
        Assert.DoesNotContain("so far", vm.GoalSoFar);
        Assert.DoesNotContain("early", vm.GoalSoFar);
        Assert.Contains("your goal's 15 games are in. The verdict comes next.", vm.Coach);

        vm.GameRunning = false;
        app.Settle();
        goal = vm.SavedGoal.Goal!;
        Assert.Equal((GoalStage.Verdict, GoalResult.Improved, false, 1), (vm.GoalStage, goal.Result, goal.Mixed, app.Verdicts));
        Assert.Equal(before.TakeLast(30).Select(Commits), goal.Baseline.Select(g => g.Of));
        Assert.Equal(played.Select(Commits), goal.Games.Select(g => g.Of));
        Assert.Equal(app.Reads.Count, app.Reads.Distinct().Count());
    });
    static GoalGame NewOf(RocketLeagueMetrics g) => new(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, Commits(g), 1);

    /// <summary>What a replay costs that cannot be read, or is read fine and still names no start frame: one read per start of the app, however
    /// often it scans. One that is gone costs nothing.</summary>
    [Fact]
    public async Task A_replay_that_gives_no_start_frame_is_read_once_per_start()
    {
        List<RocketLeagueMetrics> games = [.. Games(4).Select(g => g with { Score = "1-4", Result = "L", Conceded = [], ConcededMoments = ConcededTests.Four })];
        var h = GameHistory.Load("epic:k", Json);
        h.SetPlayer("epic:k");
        Add(h, games);
        h.Save();
        foreach (var g in games.Skip(1)) File.WriteAllText(Path.Combine(Replays, g.File), "");
        List<string> read = [];
        for (var start = 0; start < 3; start++)
        {
            h = GameHistory.Load("epic:k", Json);
            for (var scan = 0; scan < 2; scan++)
                Assert.True(await h.RecountAsync(Replays, (path, _) =>
                {
                    read.Add(Path.GetFileName(path));
                    return path.EndsWith(games[1].File) ? throw new InvalidOperationException("broken")
                        : Task.FromResult(path.EndsWith(games[3].File) ? games[3] with { } : null); // null: not found in it
                }, () => { }, default, () => false));
        }
        Assert.Equal([0, 3, 3, 3], games.Select(g => read.Count(f => f == g.File)));
    }

    /// <summary>The copy from the last change of the counting is there already: reading start frames leaves it as it is.</summary>
    [Fact]
    public async Task Reading_start_frames_keeps_the_copy_that_is_there()
    {
        var games = Games(3);
        var (h, now) = Saved(games);
        foreach (var g in games) now[g.File] = g with { Score = "1-4", Result = "L", ConcededMoments = ConcededTests.Four };
        h = GameHistory.Load("epic:k", Json);
        foreach (var g in games) h.Add(Old(now[g.File]), DateTime.UtcNow);
        h.Save();
        var before = File.ReadAllText(Json);
        await Recount(h, now); // the new counting, still without frames
        Assert.Equal((before, 3), (File.ReadAllText(h.BackupPath!), _reads));
        foreach (var g in games) now[g.File] = now[g.File] with { ConcededMoments = [.. ConcededTests.Four.Select(m => m with { StartFrame = 7 })] };
        h = GameHistory.Load("epic:k", Json);
        await Recount(h, now);
        Assert.Equal((before, 6), (File.ReadAllText(h.BackupPath!), _reads));
        Assert.All(GameHistory.Load("epic:k", Json).AllGames(), g => Assert.All(g.ConcededMoments!, m => Assert.Equal(7, m.StartFrame)));
    }

    /// <summary>The app's own scan adds start frames: the running goal, takes, calls and the summary are as they were, and it stops when the game starts.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task Start_frames_change_nothing_else(bool gameStarts)
    {
        List<RocketLeagueMetrics> before = [.. Games(34)], played = [.. GoalGames(12).Select(g => g.Result == "L" ? g with { Score = "1-4", ConcededMoments = ConcededTests.Four } : g)];
        var h = GameHistory.Load("epic:k", Json);
        h.SetPlayer("epic:k");
        Add(h, [.. before, .. played]);
        h.Save();
        var now = before.Concat(played).ToDictionary(g => g.File, g => g with { ConcededMoments = g.ConcededMoments is null ? null : [.. g.ConcededMoments.Select(m => m with { StartFrame = 9 })] });
        foreach (var g in now.Keys) File.WriteAllText(Path.Combine(Replays, g), "");
        var words = new InMemoryDebriefStore();
        foreach (var g in played[^3..]) words.Save(new GameDebrief(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, "Said about " + g.File));
        words.Save(new SessionDebrief(Now.AddMinutes(-41), Now, [.. played[^3..].Select(g => g.File)], 2, 1, "Said."));
        static GoalGame Of(RocketLeagueMetrics g) => new(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, Commits(g), 1);
        var goal = new Goal(Dc, 2, Start, [.. before.TakeLast(Goals.MaxBaseline).Select(Of)]) { Counting = 1, Games = [.. played.Select(Of)] };
        static string Card(ReplayEntry e) => $"{e.Title}|{e.Details}|{e.Verdict}|{e.VerdictMark}|{e.Take}|{e.ConcededLabel}|{string.Join(",", e.ConcededRows.Select(r => r.Time + r.Line))}";
        string All(MainViewModel v) => string.Join("\n", v.Replays.Select(Card)) + $"{v.SummaryLine}|{v.SummaryRecord}|{v.StripTake}|{v.GoalSoFar}|{v.GoalCount}|{v.GoalTitle}|{v.WinLoss}";
        var (first, reads) = ("", 0);
        var losses = played.Count(g => g.Result == "L");
        var (vm, takes, verdicts) = await StartApp(h, now, goal, v =>
        {
            if (reads++ == 0) first = All(v);
            if (gameStarts) v.GameRunning = true;
        }, words: words);
        Assert.Equal((gameStarts ? 1 : losses, 0, 0), (reads, takes, verdicts));
        Assert.Equal(goal.Games, vm.SavedGoal.Goal!.Games);
        Assert.Equal((goal.Baseline, GoalStage.Running, true), (vm.SavedGoal.Goal.Baseline, vm.GoalStage, vm.HistoryRead));
        if (!gameStarts) Assert.Equal(first, All(vm));
        else Assert.Equal((3, true, null), (vm.Replays.Count, vm.LastSession, vm.Latest));
        var next = GameHistory.Load("epic:k", Json).AllGames();
        Assert.Equal((46, gameStarts ? 1 : losses), (next.Count, next.Count(g => g.ConcededMoments?.All(m => m.StartFrame == 9) == true)));
    }

    /// <summary>The app's watcher checks twice at once while old games are read again: one card, one take, and every old game is done.</summary>
    [Fact]
    public async Task A_replay_saved_meanwhile_and_checked_twice_at_once_is_one_game()
    {
        var games = Games(12);
        var live = GoalGame(Story.Improved, 14);
        var (h, now) = Saved(games);
        now[live.File] = live;
        var watcher = new GameWatcher(new("Test", "nope", Replays, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite), TimeSpan.Zero);
        watcher.Started(DateTime.UtcNow.AddMinutes(-1));
        var (wired, reported) = (false, 0);
        var (vm, takes, _) = await StartApp(h, now, null, v =>
        {
            if (wired) return;
            wired = true;
            watcher.ReplaySaved += path => { if (path.EndsWith(live.File, StringComparison.Ordinal)) { Interlocked.Increment(ref reported); Dispatcher.UIThread.Post(() => _ = v.OnReplaySaved(path)); } };
            File.WriteAllText(Path.Combine(Replays, live.File), "x");
            watcher.Notice(Path.Combine(Replays, live.File));
            var later = DateTime.UtcNow.AddMinutes(1);
            Task.WaitAll([.. Enumerable.Range(0, 2).Select(_ => Task.Factory.StartNew(() => watcher.Flush(later), TaskCreationOptions.LongRunning))]);
        }, v => v.Replays.Count > 0 && v.Replays[0].HasTake);
        Assert.Equal((1, 1, 1), (reported, vm.Replays.Count, takes));
        var next = GameHistory.Load("epic:k", Json);
        Assert.Equal(13, next.AllGames().Count);
        Assert.All(next.AllGames(), g => Assert.Equal(1, g.Counting));
    }

    /// <summary>
    /// The cards put back at the start, before the old games are counted again, end up as the next start would show them: the numbers, the
    /// comparison, the goals against and the summary's line. With the game closed (the last session) and running (a session picked up again): then
    /// they follow when it closes.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task Cards_already_on_screen_follow_and_keep_their_takes(bool running)
    {
        List<RocketLeagueMetrics> games = [.. Games(34), .. GoalGames(15).Select(g => g.Result == "L" ? g with { Score = "1-4", ConcededMoments = ConcededTests.Four } : g)];
        var tonight = games[^3..];
        var (h, now) = Saved(games);
        File.Delete(Path.Combine(Replays, tonight[0].File)); // this one keeps its own numbers, but its usual moves
        var words = new InMemoryDebriefStore();
        foreach (var g in tonight) words.Save(new GameDebrief(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, "Said about " + g.File));
        var started = Now.AddMinutes(-41);
        words.Save(new SessionDebrief(started, Now, [.. tonight.Select(g => g.File)], 2, 1, "Said about tonight."));

        static object Card(ReplayEntry e) => (e.Title, e.Details, e.Verdict, e.VerdictMark, e.Take, e.TakeState, e.ConcededLabel, e.ConcededRows.Count,
            string.Join(", ", e.Vs!.Stats.Select(s => $"{s.ThisText}/{s.UsualText}")));
        object All(MainViewModel v) => (string.Join("\n", v.Replays.Select(Card)), v.SummaryLine, v.SummaryRecord, v.SummaryTake, v.StripTake, running ? "" : v.HeroPose); // a restored summary leaves his face to the take
        object? first = null;
        var (vm, takes, _) = await StartApp(h, now, null, v => first ??= All(v), words: words, gameStarted: running ? started : null);
        if (running)
        {
            Assert.Null(first); // nothing was read
            await Ui(() =>
            {
                vm.GameRunning = false;
                for (var since = Stopwatch.StartNew(); !vm.HistoryRead && since.Elapsed < TimeSpan.FromMinutes(1); Thread.Sleep(5)) Dispatcher.UIThread.RunJobs();
                Dispatcher.UIThread.RunJobs();
            });
        }

        var next = new MainViewModel(vm.Settings) { History = GameHistory.Load("epic:k", Json), Debriefs = words, Clock = () => Now };
        next.Refresh();
        next.Restore();
        Assert.Equal((3, !running), (vm.Replays.Count, vm.Restored));
        Assert.NotEqual(first, All(vm));
        Assert.Equal(All(next), All(vm));
        Assert.Equal(tonight.Select((g, i) => Commits(i == 0 ? Old(g) : g)).Reverse(), vm.Replays.Select(r => Commits(r.Game!)));
        Assert.Contains(vm.Replays, r => r.ConcededRows.Count == ConcededTests.Four.Count());
        Assert.Equal(0, takes);
    }

    /// <summary>Reading new replays shows how far it is; counting old ones again after that shows nothing.</summary>
    [Fact]
    public async Task No_progress_is_shown_while_old_games_are_counted_again()
    {
        var (h, now) = Saved(Games(12));
        var unread = GoalGame(Story.Improved, 14);
        now[unread.File] = unread;
        File.WriteAllText(Path.Combine(Replays, unread.File), "");
        List<bool> scanning = [];
        var shown = false;
        await StartApp(h, now, null, v =>
        {
            if (scanning.Count == 0) v.PropertyChanged += (_, _) => shown |= v.Scanning;
            scanning.Add(v.Scanning);
        });
        Assert.Equal((13, true, false), (scanning.Count, shown, scanning[^1]));
    }

    /// <summary>Only the refresh is on the UI thread: reading a replay again and saving are not.</summary>
    [Fact]
    public async Task Old_games_are_read_and_saved_off_the_UI_thread()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        List<bool> onUi = [];
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var app = new CouchDebrief.App.App();
            var vm = app._vm = new MainViewModel(new Settings { PlayerId = "epic:k" }) { History = h, Clock = () => Now };
            app.CanRead = () => true;
            app.ReadReplay = (path, _, _) =>
            {
                lock (onUi) onUi.Add(Dispatcher.UIThread.CheckAccess());
                return Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]);
            };
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            app.Scan();
            // The UI thread does nothing here, so a run that needed it for the reads or the saves could not finish.
            Assert.True(app._backfill.Wait(TimeSpan.FromMinutes(1)));
            Assert.Equal(12, GameHistory.Load("epic:k", Json).AllGames().Count(g => g.Counting == 1));
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HistoryRead);
        }, CancellationToken.None);
        Assert.Equal(Enumerable.Repeat(false, 12), onUi);
    }

    /// <summary>A damaged file is kept before the next save replaces it: the replays of its games may be gone.</summary>
    [Theory, InlineData("{\"Version\":3,\"Games\":[{"), InlineData("null"), InlineData("")]
    public void A_damaged_history_is_kept(string damaged)
    {
        File.WriteAllText(Json, damaged);
        GameHistory.Load("epic:k", Json).Save();
        Assert.Equal(damaged, File.ReadAllText(Json + ".bad"));
        Assert.Empty(GameHistory.Load("epic:k", Json).AllGames());
    }

    /// <summary>JSON that parses with nulls in it: a copy is kept, and every whole game stays.</summary>
    [Theory, InlineData("Games"), InlineData("a game"), InlineData("its numbers"), InlineData("its players"), InlineData("Skipped")]
    public async Task A_history_with_nulls_in_it_keeps_its_whole_games(string which)
    {
        var games = Games(12);
        var (_, now) = Saved(games);
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Json))!;
        var list = root["Games"]!.AsArray();
        if (which is "Games" or "Skipped") root[which] = null;
        else if (which == "a game") list[3] = null;
        else if (which == "its numbers") list[3]!["Game"] = null;
        else list[3]!["Game"]!["Players"] = null;
        var text = root.ToJsonString();
        File.WriteAllText(Json, text);

        var h = GameHistory.Load("epic:k", Json);
        Assert.False(h.Knows("x.replay"));
        var left = which switch { "Games" => 0, "Skipped" => 12, _ => 11 };
        Assert.Equal(left, h.AllGames().Count);
        await Recount(h, now);
        h.Skip("x.replay", "epic:k");
        h.Save();
        Assert.Equal(text, File.ReadAllText(Json + ".bad"));
        Assert.Equal(left, GameHistory.Load("epic:k", Json).AllGames().Count(g => g.Counting == 1));
        Assert.Single(Directory.GetFiles(_dir, "*.bad*"));
    }

    /// <summary>Damaged again later: the first copy may hold more than what was rebuilt since. The same damage is not copied at every start.</summary>
    [Theory, InlineData("history"), InlineData("debriefs"), InlineData("goals")]
    public void A_second_damage_keeps_the_first_copy(string which)
    {
        var path = Path.Combine(_dir, which + ".json");
        Action load = which switch
        {
            "history" => () => GameHistory.Load("epic:k", path),
            "debriefs" => () => FileDebriefStore.Load("epic:k", path),
            _ => () => GoalStore.Load("epic:k", path),
        };
        foreach (var damage in (string[])["{\"first\":", "null", "null", "{\"third\":"])
        {
            File.WriteAllText(path, damage);
            load();
        }
        Assert.Equal(["{\"first\":", "null", "{\"third\":"], Directory.GetFiles(_dir, which + ".json.bad*").Order(StringComparer.Ordinal).Select(File.ReadAllText));
    }

    // ---- The goal ----

    /// <summary>The history file could not be used this run (locked, or from a newer copy): the goal waits for one that has every game.</summary>
    [Fact]
    public async Task A_goal_is_not_counted_again_from_a_history_that_was_not_read()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(12)];
        var (_, now) = Saved([.. before, .. played]);
        foreach (var g in before) File.Delete(Path.Combine(Replays, g.File)); // only the saved file still has these
        var newer = File.ReadAllText(Json).Replace("\"Version\":3", "\"Version\":99");
        Assert.Contains("99", newer);
        File.WriteAllText(Json, newer);
        var goal = OldGoal(before, played);
        var (vm, _, _) = await StartApp(GameHistory.Load("epic:k", Json), now, goal);
        var after = vm.SavedGoal.Goal!;
        Assert.Equal((0, false, 12), (after.Counting, after.Mixed, after.Games.Count));
        Assert.Equal(goal.Baseline, after.Baseline);
        Assert.Equal(newer, File.ReadAllText(Json));
    }

    /// <summary>A goal set and played before the change: old numbers on both sides.</summary>
    static Goal OldGoal(IEnumerable<RocketLeagueMetrics> before, IEnumerable<RocketLeagueMetrics> games)
    {
        static GoalGame Of(RocketLeagueMetrics g) => new(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, Commits(Old(g)), 1);
        return new(Dc, 2, Start, [.. before.TakeLast(Goals.MaxBaseline).Select(Of)]) { Games = [.. games.Select(Of)] };
    }

    /// <summary>The app's own scan with only the parser faked.</summary>
    async Task<(MainViewModel Vm, int Takes, int Verdicts)> StartApp(GameHistory h, Dictionary<string, RocketLeagueMetrics> now, Goal? goal, Action<MainViewModel>? onRead = null,
        Func<MainViewModel, bool>? done = null, IDebriefStore? words = null, DateTime? gameStarted = null)
    {
        var (takes, verdicts) = (0, 0);
        MainViewModel vm = null!;
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var store = GoalStore.InMemory();
            store.Save(goal);
            var app = new CouchDebrief.App.App();
            app._vm = vm = new MainViewModel(new Settings { PlayerId = "epic:k", AiModel = "x", AiKeyProtected = "x", Unread = true })
            {
                History = h, SavedGoal = store, Clock = () => Now, Debriefs = words ?? new InMemoryDebriefStore(), GameStartedAt = () => gameStarted, Rescan = app.Scan, Analyze = (path, ct) => Task.Run(() => app.AnalyzeAsync(path, ct), ct),
                AskCoach = (_, _, _) => { takes++; return Task.FromResult("Call it."); }, AskGoal = (_, _) => { verdicts++; return Task.FromResult("Good."); },
            };
            vm.Refresh();
            vm.Restore();
            app.CanRead = () => true;
            app.ReadReplay = (path, _, _) =>
            {
                if (onRead is not null) Dispatcher.UIThread.Invoke(() => { vm.Refresh(); onRead(vm); });
                return Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]);
            };
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            app.Scan();
            for (var since = Stopwatch.StartNew(); !(app._backfill.IsCompleted && vm.HistoryRead && done?.Invoke(vm) != false) && since.Elapsed < TimeSpan.FromMinutes(1);) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
            Dispatcher.UIThread.RunJobs();
        }, CancellationToken.None);
        return (vm, takes, verdicts);
    }

    [Fact]
    public async Task A_running_goal_gets_the_new_numbers_on_both_sides_and_no_verdict_before_that()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played]);
        var early = false;
        // 14 counted before the change; the 15th is in the history, so the goal is one look away from its verdict.
        var (vm, takes, verdicts) = await StartApp(h, now, OldGoal(before, played.Take(14)), v => early |= v.GoalStage == GoalStage.Verdict);
        Assert.False(early);
        var goal = vm.SavedGoal.Goal!;
        Assert.Equal(before.TakeLast(30).Select(Commits), goal.Baseline.Select(g => g.Of));
        Assert.Equal(played.Select(Commits), goal.Games.Select(g => g.Of));
        Assert.Equal((Start, GoalResult.Improved, null), (goal.Start, goal.Result, vm.Scan));
        Assert.Equal((0, 1), (takes, verdicts)); // the verdict's words, nothing for old games
    }

    /// <summary>The app closed after the games were saved and before the goal was: the next start does the goal, without reading a replay.</summary>
    [Fact]
    public async Task Closed_between_the_games_and_the_goal_the_next_start_does_the_goal()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(12)];
        var (h, now) = Saved([.. before, .. played]);
        await Recount(h, now);
        var read = false;
        var (vm, _, _) = await StartApp(GameHistory.Load("epic:k", Json), now, OldGoal(before, played), _ => read = true);
        var goal = vm.SavedGoal.Goal!;
        Assert.Equal((false, 1, false), (read, goal.Counting, goal.Mixed));
        Assert.Equal(before.TakeLast(30).Select(Commits), goal.Baseline.Select(g => g.Of));
        Assert.Equal(played.Select(Commits), goal.Games.Select(g => g.Of));
    }

    MainViewModel Vm(GameHistory h, Goal goal)
    {
        var vm = new MainViewModel(new Settings { PlayerId = "epic:k" }) { History = h, Clock = () => Now };
        vm.SavedGoal.Save(goal);
        return vm;
    }

    /// <summary>
    /// A scan that finds no old replay leaves a running goal alone. It is counted again when a later scan finds them; if the 15th game comes
    /// first it ends without a comparison, but never before a scan has run or from a history that could not be read.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task A_goal_waits_for_replays_that_are_not_there(bool theyComeBack)
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played.Take(12)]);
        var goal = OldGoal(before, played.Take(12));
        var vm = Vm(h, goal);
        Directory.Move(Replays, Path.Combine(_dir, "away"));
        Directory.CreateDirectory(Replays);

        await Recount(h, now);
        vm.EndScan(completed: true);
        Assert.Same(goal, vm.SavedGoal.Goal);

        if (theyComeBack)
        {
            Directory.Delete(Replays);
            Directory.Move(Path.Combine(_dir, "away"), Replays);
            await Recount(h, now);
            vm.EndScan(completed: true);
            Assert.Equal((1, false, 12), (vm.SavedGoal.Goal!.Counting, vm.SavedGoal.Goal.Mixed, vm.SavedGoal.Goal.Games.Count));
            Assert.Equal(before.TakeLast(30).Select(Commits), vm.SavedGoal.Goal.Baseline.Select(g => g.Of));
            return;
        }
        Add(h, played.Skip(12));
        vm.HistoryRead = false; // an app start, before its scan
        vm.Refresh();
        Assert.Equal((15, null), (vm.SavedGoal.Goal!.Games.Count, vm.SavedGoal.Goal.Result));
        vm.EndScan(completed: true);
        var done = vm.SavedGoal.Goal!;
        Assert.Equal((true, GoalResult.NoChange), (done.Mixed, done.Result));
        Assert.Equal(goal.Games, done.Games.Take(12));
        Assert.Equal(goal.Baseline, done.Baseline);
    }

    /// <summary>The copy could not be made and the 15th game lands in the same run: the goal waits, and that replay starts the scan that does it.</summary>
    [Fact]
    public async Task A_goal_at_its_last_game_waits_while_the_copy_cannot_be_made()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played.Take(14)]);
        now[played[14].File] = played[14];
        var blocked = Directory.CreateDirectory(h.BackupPath + ".tmp"); // the copy cannot be written
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var app = new CouchDebrief.App.App();
            var vm = app._vm = new MainViewModel(new Settings { PlayerId = "epic:k", Unread = true })
            { History = h, Clock = () => Now, Analyze = (path, ct) => Task.Run(() => app.AnalyzeAsync(path, ct), ct) };
            vm.SavedGoal.Save(OldGoal(before, played.Take(14)));
            void Until(Func<bool> done)
            {
                for (var since = Stopwatch.StartNew(); !done() && since.Elapsed < TimeSpan.FromMinutes(1);) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                Dispatcher.UIThread.RunJobs();
                Assert.True(done());
            }
            app.CanRead = () => true;
            app.ReadReplay = (path, _, _) => Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]);
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            app.Scan();
            Until(() => app._backfill.IsCompleted);
            Assert.Equal((false, null), (vm.HistoryRead, vm.Scan));

            var last = Path.Combine(Replays, played[14].File);
            File.WriteAllText(last, "");
            h.Add(played[14], DateTime.UtcNow); // seen by the goal before the next scan
            vm.Refresh();
            Assert.Equal((15, null), (vm.SavedGoal.Goal!.Games.Count, vm.SavedGoal.Goal.Result));

            blocked.Delete();
            _ = vm.OnReplaySaved(last);
            Until(() => vm.HistoryRead);
            var goal = vm.SavedGoal.Goal!;
            Assert.Equal((1, false, GoalResult.Improved), (goal.Counting, goal.Mixed, goal.Result));
            Assert.Equal(played.Select(Commits), goal.Games.Select(g => g.Of));
        }, CancellationToken.None);
    }

    /// <summary>
    /// The folder is away at the start, or goes away during the reads, with the goal at its last game: the goal waits. When the folder is back,
    /// the next saved replay starts the one scan that does the rest.
    /// </summary>
    [Theory, InlineData(-1), InlineData(0), InlineData(3), InlineData(48)]
    public async Task A_goal_at_its_last_game_waits_for_a_folder_that_went_away(int readsBefore)
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played]);
        RocketLeagueMetrics Next(int n) => now[$"next{n}.replay"] = played[14] with { File = $"next{n}.replay", Date = Now.AddMinutes(n).ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) };
        var away = Path.Combine(_dir, "away");
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var app = new CouchDebrief.App.App();
            var vm = app._vm = new MainViewModel(new Settings { PlayerId = "epic:k", Unread = true })
            { History = h, Clock = () => Now, Analyze = (path, ct) => Task.Run(() => app.AnalyzeAsync(path, ct), ct) };
            vm.SavedGoal.Save(OldGoal(before, played.Take(14)));
            var (scans, reads, gone) = (0, 0, false);
            app.CanRead = () => { scans++; return true; };
            app.ReadReplay = (path, _, _) =>
            {
                if (!gone && readsBefore >= 0 && reads++ == readsBefore) { gone = true; Directory.Move(Replays, away); }
                return File.Exists(path) ? Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]) : throw new FileNotFoundException();
            };
            void Settle()
            {
                for (var since = Stopwatch.StartNew(); (!app._backfill.IsCompleted || since.ElapsedMilliseconds < 200) && since.Elapsed < TimeSpan.FromMinutes(1);) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                Dispatcher.UIThread.RunJobs();
                Assert.True(app._backfill.IsCompleted);
            }
            void Live(RocketLeagueMetrics g)
            {
                var path = Path.Combine(Replays, g.File);
                File.WriteAllText(path, "");
                var reading = vm.OnReplaySaved(path);
                for (var since = Stopwatch.StartNew(); !reading.IsCompleted && since.Elapsed < TimeSpan.FromMinutes(1);) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
                Settle();
            }
            if (readsBefore < 0) Directory.Move(Replays, away);
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            app.Scan();
            Settle();
            Assert.Equal((false, null, false), (vm.HistoryRead, vm.SavedGoal.Goal!.Result, vm.SavedGoal.Goal.Mixed));

            Directory.Move(away, Replays);
            var first = scans;
            Live(Next(1));
            var goal = vm.SavedGoal.Goal!;
            Assert.Equal((first + 1, true, false, GoalResult.Improved), (scans, vm.HistoryRead, goal.Mixed, goal.Result));
            Assert.All(h.AllGames(), g => Assert.Equal(1, g.Counting));
            Live(Next(2));
            Assert.Equal(first + 1, scans); // all read: no more scans
        }, CancellationToken.None);
    }

    /// <summary>One old or one new replay goes away during its read, in a folder that stays: that scan is not complete, the next one is.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task A_replay_that_goes_away_during_the_scan_leaves_it_open(bool old)
    {
        var games = Games(12);
        var (h, now) = Saved(old ? games : [.. games.Skip(1)]);
        now[games[0].File] = games[0];
        var path = Path.Combine(Replays, games[0].File);
        File.WriteAllText(path, "");
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var app = new CouchDebrief.App.App();
            var vm = app._vm = new MainViewModel(new Settings { PlayerId = "epic:k", Unread = true }) { History = h, Clock = () => Now };
            app.CanRead = () => true;
            app.ReadReplay = (p, _, _) =>
            {
                if (p != path) return Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(p)]);
                File.Delete(p);
                throw new FileNotFoundException();
            };
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            foreach (var complete in (bool[])[false, true])
            {
                app.Scan();
                Assert.True(app._backfill.Wait(TimeSpan.FromMinutes(1)));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(complete, vm.HistoryRead);
            }
        }, CancellationToken.None);
    }

    /// <summary>The folder goes away before the first look at the files, or right after the last read.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task Counting_again_is_not_done_when_the_folder_is_gone(bool atOnce)
    {
        var (h, now) = Saved(Games(3));
        if (atOnce) Directory.Delete(Replays, recursive: true);
        Assert.False(await h.RecountAsync(Replays, (path, _) =>
        {
            if (++_reads == 3) Directory.Delete(Replays, recursive: true);
            return Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]);
        }, () => { }, default));
        Assert.Equal((3, atOnce ? 0 : 3), (h.AllGames().Count, h.AllGames().Count(g => g.Counting == 1)));
    }

    /// <summary>Only replays too old for the normal scan are left: a copy that cannot be made leaves that scan open too.</summary>
    [Fact]
    public async Task With_only_very_old_replays_a_failed_copy_leaves_the_scan_open()
    {
        var games = Games(12);
        var (h, now) = Saved(games);
        foreach (var g in games) File.SetLastWriteTime(Path.Combine(Replays, g.File), DateTime.Now.AddDays(-200));
        var blocked = Directory.CreateDirectory(h.BackupPath + ".tmp");
        await ScreenshotTests.Session.Dispatch(() =>
        {
            var app = new CouchDebrief.App.App();
            var vm = app._vm = new MainViewModel(new Settings { PlayerId = "epic:k", Unread = true }) { History = h, Clock = () => Now };
            app.CanRead = () => true;
            app.ReadReplay = (path, _, _) => Task.FromResult<RocketLeagueMetrics?>(now[Path.GetFileName(path)]);
            app._watched = (new GameDefinition("Rocket League", "RocketLeague", Replays, "*.replay"), default);
            foreach (var copied in (bool[])[false, true])
            {
                if (copied) blocked.Delete();
                app.Scan();
                Assert.True(app._backfill.Wait(TimeSpan.FromMinutes(1)));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal((copied, copied ? 12 : 0), (vm.HistoryRead, h.AllGames().Count(g => g.Counting == 1)));
            }
        }, CancellationToken.None);
    }

    /// <summary>A damaged history is rebuilt from the replays still there. The goal keeps the games only it still knows, on both sides.</summary>
    [Fact]
    public async Task A_history_rebuilt_after_damage_takes_nothing_from_a_goal()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        File.WriteAllText(Json, "{\"Version\":3,\"Games\":[{");
        var h = GameHistory.Load("epic:k", Json);
        Add(h, before);                      // enough earlier games to compare with
        Add(h, played.Skip(3).Take(9));      // but three of the goal's own are gone
        var goal = OldGoal(before, played.Take(12)) with { BaselineOpen = true };
        var vm = Vm(h, goal);
        await Recount(h, []);
        vm.EndScan(completed: true);
        Assert.Same(goal, vm.SavedGoal.Goal);

        Add(h, played.Skip(12));
        vm.Refresh();
        Assert.Equal((true, GoalResult.NoChange, 15), (vm.SavedGoal.Goal!.Mixed, vm.SavedGoal.Goal.Result, vm.SavedGoal.Goal.Games.Count));
        Assert.Equal(goal.Games, vm.SavedGoal.Goal.Games.Take(12));
    }

    /// <summary>The 15th game is in while the history file is locked or from a newer copy: the next start may still count the goal again.</summary>
    [Fact]
    public void At_the_last_game_a_goal_waits_for_a_history_that_can_be_read()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        File.WriteAllText(Json, "{\"Version\":99}");
        var h = GameHistory.Load("epic:k", Json);
        Assert.True(h.Unread);
        Add(h, played.Skip(14));
        var vm = Vm(h, OldGoal(before, played.Take(14)));
        vm.EndScan(completed: true);
        Assert.Equal((15, null, false), (vm.SavedGoal.Goal!.Games.Count, vm.SavedGoal.Goal.Result, vm.SavedGoal.Goal.Mixed));
    }

    [Fact]
    public async Task A_finished_goal_stays_as_it_was()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played]);
        var done = OldGoal(before, played) with { Result = GoalResult.Worse, Verdict = "Wrong way." };
        var (vm, takes, verdicts) = await StartApp(h, now, done);
        Assert.Same(done, vm.SavedGoal.Goal);
        Assert.All(h.AllGames(), g => Assert.Equal(1, g.Counting));
        Assert.Equal((0, 0), (takes, verdicts));
    }

    [Fact]
    public async Task A_counted_game_whose_replay_is_gone_no_longer_counts()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(12)];
        var (h, now) = Saved([.. before, .. played]);
        File.Delete(Path.Combine(Replays, played[3].File));
        var (vm, _, _) = await StartApp(h, now, OldGoal(before, played));
        Assert.Equal((11, GoalStage.Running, 46), (vm.SavedGoal.Goal!.Games.Count, vm.GoalStage, h.AllGames().Count));
        Assert.DoesNotContain(played[3].File, vm.SavedGoal.Goal.Games.Select(g => g.File));
    }

    /// <summary>The same play, but the replays from before the goal are gone: old counting would make it look better.</summary>
    [Fact]
    public async Task Without_enough_earlier_replays_the_goal_gets_no_better_or_worse()
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played]);
        foreach (var g in before) File.Delete(Path.Combine(Replays, g.File));
        var (vm, _, verdicts) = await StartApp(h, now, OldGoal(before, played.Take(5)));
        var goal = vm.SavedGoal.Goal!;
        Assert.Equal((true, GoalResult.NoChange, 15, 1), (goal.Mixed, goal.Result, goal.Games.Count, verdicts));
        Assert.Contains("can't be compared", CoachPrompt.BuildGoal(goal, "John").System);
        Assert.Contains("nothing fair to compare", Goals.LocalVerdict(goal));
    }

    // ---- One extra topic ----

    [Fact]
    public void Next_to_a_goal_and_something_to_fix_spacing_stays_out()
    {
        Dictionary<string, double> Me(double dc, double cars) => new() { ["team"] = 0, ["minutes"] = 5, ["double_commits"] = dc, [Baseline.TeamDistance] = cars };
        RocketLeagueMetrics G(int ago, double dc, double cars)
        {
            var g = Game(Now.AddDays(-ago), false, dc);
            return g with { Players = g.Players.ToDictionary(p => p.Key, p => p.Key == g.Me ? Me(dc, cars) : p.Value) };
        }
        var usual = Enumerable.Range(1, 6).Select(i => G(i, 2, 27)).ToList();
        string Prompt(double dc, string? goal) => CoachPrompt.Build(G(0, dc, 14), "John", usual: Baseline.Compare(G(0, dc, 14), usual), goal: goal).User;
        Assert.Contains(Baseline.TeamDistance, Prompt(6, null));
        Assert.DoesNotContain(Baseline.TeamDistance, Prompt(6, Dc));
        Assert.DoesNotContain(Baseline.TeamDistance, Prompt(6, Accuracy));
        var free = Prompt(2, Accuracy); // nothing to fix: no goal in the prompt either
        Assert.Contains(Baseline.TeamDistance, free);
        Assert.DoesNotContain("\"goal\"", free);
    }

    /// <summary>The player or the folder changes while old games wait for the game to close: nothing of before is read, and nothing loops.</summary>
    [Theory, InlineData("player"), InlineData("folder"), InlineData("no folder")]
    public Task A_change_while_the_old_games_wait_drops_the_wait(string what) => Ui(() =>
    {
        var (h, now) = Saved(Games(6));
        var app = new Launch(Replays, h, now, running: true);
        var vm = app.Vm;
        Assert.True(vm.RecountWaits);
        if (what == "player")
        {
            h.SetPlayer("epic:other"); // as Settings' Saved does
            vm.Settings = vm.Settings with { PlayerId = "epic:other" };
            app.App.Scan();
            _ = vm.OnPlayerChanged();
        }
        else
        {
            var other = Path.Combine(_dir, "other");
            if (what == "folder") Directory.CreateDirectory(other);
            app.App._watched = (new GameDefinition("Rocket League", "RocketLeague", other, "*.replay"), default);
            app.App.Scan();
        }
        app.Settle();
        var reads = app.Reads.Count;
        Assert.Equal((what == "player" ? 6 : 0, false, what != "no folder"), (reads, vm.RecountWaits, vm.HistoryRead));
        for (var i = 0; i < 3; i++)
        {
            vm.GameRunning = false;
            app.Settle();
            vm.GameRunning = true;
            app.Settle();
        }
        Assert.Equal((reads, what != "no folder"), (app.Reads.Count, vm.HistoryRead));
    });

    /// <summary>The change comes while the re-read of the old games is under way, with the game closed.</summary>
    [Fact]
    public Task Another_player_in_the_middle_of_the_waiting_work_gets_only_his_own_numbers() => Ui(() =>
    {
        var (h, now) = Saved(Games(6));
        var app = new Launch(Replays, h, now, running: true);
        var (vm, gate) = (app.Vm, new TaskCompletionSource());
        app.OnRead = _ => app.Reads.Count == 2 ? gate.Task : Task.CompletedTask;
        vm.GameRunning = false;
        for (var since = Stopwatch.StartNew(); app.Reads.Count < 2 && since.Elapsed < TimeSpan.FromMinutes(1); Thread.Sleep(5)) Dispatcher.UIThread.RunJobs();
        h.SetPlayer("epic:other");
        vm.Settings = vm.Settings with { PlayerId = "epic:other" };
        app.App.Scan();
        _ = vm.OnPlayerChanged();
        gate.SetResult();
        app.Settle();
        Assert.Equal((2 + 6, 6, true, false), (app.Reads.Count, h.AllGames().Count, vm.HistoryRead, vm.RecountWaits));
        Assert.All(h.AllGames(), g => Assert.Equal(1, g.Counting));
    });

    /// <summary>Some old replays cannot be read: start and close, over and over, tries each once.</summary>
    [Fact]
    public Task Broken_old_replays_are_not_read_at_every_close() => Ui(() =>
    {
        var (h, now) = Saved(Games(6));
        var app = new Launch(Replays, h, now, running: true);
        app.OnRead = file => file == now.Keys.First() ? Task.FromException(new InvalidOperationException("broken")) : Task.CompletedTask;
        for (var i = 0; i < 4; i++)
        {
            app.Vm.GameRunning = false;
            app.Settle();
            app.Vm.GameRunning = true;
            app.Settle();
        }
        Assert.Equal((6, 6, true), (app.Reads.Count, app.Reads.Distinct().Count(), app.Vm.HistoryRead));
    });

    /// <summary>The 15th game's file is there when the game closes, but the app hears of it only after the waiting work has begun.</summary>
    [Fact]
    public Task A_last_replay_heard_of_after_the_close_gives_one_card_and_one_verdict() => Ui(() =>
    {
        var before = Games(34);
        List<RocketLeagueMetrics> played = [.. GoalGames(15)];
        var (h, now) = Saved([.. before, .. played.Take(14)]);
        now[played[14].File] = played[14];
        var app = new Launch(Replays, h, now, running: true, OldGoal(before, played.Take(14)));
        File.WriteAllText(Path.Combine(Replays, played[14].File), "");
        app.Vm.GameRunning = false;
        _ = app.Save(played[14]);
        app.Settle();
        var goal = app.Vm.SavedGoal.Goal!;
        Assert.Equal((GoalStage.Verdict, GoalResult.Improved, false, 1), (app.Vm.GoalStage, goal.Result, goal.Mixed, app.Verdicts));
        Assert.Equal(played.Select(Commits), goal.Games.Select(g => g.Of));
        Assert.Single(app.Vm.Replays, r => r.Game?.File == played[14].File);
        Assert.Equal(49, h.AllGames().Count);
        Assert.InRange(app.Reads.Count(f => f == played[14].File), 1, 2);
    });
}
