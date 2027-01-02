using System.Globalization;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>A replay saved late, from the in-game match history: its bubble goes where the match was played, in the order of the games.</summary>
[Collection(HeadlessUi.Name)]
public class LateReplayTests
{
    /// <summary>On the UI thread, as in the app: on the thread pool a take could come in while the test reads the conversation.</summary>
    static Task Ui(Func<Task> test) => ScreenshotTests.Session.Dispatch(async () => { await test(); return true; }, CancellationToken.None);

    static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw"), NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
        London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    static long Epoch(string utc) => new DateTimeOffset(DateTime.ParseExact(utc, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>Fails before the fix: the bubbles came in the order of the saves, 20:07, 20:24, 20:16.</summary>
    [Fact]
    public Task Bubbles_stand_in_the_order_the_games_were_played() => Ui(async () =>
    {
        DateTime[] played = [new(2026, 12, 17, 20, 7, 0), new(2026, 12, 17, 20, 24, 0), new(2026, 12, 17, 20, 16, 0)]; // in the order they are saved
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(played[int.Parse(path, CultureInfo.InvariantCulture)], win: true)),
            AskCoach = (_, _, _) => Task.FromResult("Fine."),
        };
        for (var i = 0; i < played.Length; i++)
        {
            clock = i < 2 ? played[i] : new(2026, 12, 17, 20, 44, 0);
            await vm.OnReplaySaved(i.ToString(CultureInfo.InvariantCulture));
        }

        Assert.Equal(["20:07", "20:16", "20:24"], vm.Talk.OfType<TalkTake>().Select(t => t.Label!.When));
    });

    /// <summary>Steam moves the files out when the account changes: what was said stays, in its order, session and mark. "0" and the others were
    /// never files here, and a replay read from disk again would throw.</summary>
    [Fact]
    public Task Order_sessions_and_the_mark_need_no_file() => Ui(async () =>
    {
        DateTime[] played = [new(2026, 12, 16, 21, 3, 0), new(2026, 12, 17, 20, 7, 0), new(2026, 12, 17, 20, 24, 0), new(2026, 12, 17, 20, 16, 0)];
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var history = GameHistory.InMemory();
        var words = new InMemoryDebriefStore();
        var old = DashboardFixture.Game(played[0], win: true);
        history.Add(old, played[0].ToUniversalTime());
        words.Save(new GameDebrief(old.File, played[0], "W", "Old words."));
        var read = new HashSet<string>();
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, History = history, Debriefs = words, GameRunning = true,
            PlaySessions = [new(new(2026, 12, 16, 21, 0, 0), new(2026, 12, 16, 21, 5, 0))],
            Analyze = (path, _) => read.Add(path) ? Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(played[int.Parse(path, CultureInfo.InvariantCulture)], win: true))
                : throw new FileNotFoundException(path),
            AskCoach = (_, _, _) => Task.FromResult("Fine."),
        };
        for (var i = 1; i < played.Length; i++)
        {
            clock = i < 3 ? played[i] : new(2026, 12, 17, 20, 44, 0);
            await vm.OnReplaySaved(i.ToString(CultureInfo.InvariantCulture));
        }
        vm.Refresh();
        vm.CatchUp();
        vm.ToggleSessionCommand.Execute(vm.Talk.OfType<TalkSession>().Single());

        var takes = vm.Talk.OfType<TalkTake>().ToList();
        Assert.Equal(["21:03", "20:07", "20:16", "20:24"], takes.Select(t => t.Label!.When));
        Assert.Equal([true, false, false, false], takes.Select(t => t.Old));
        Assert.Equal([false, false, true, false], takes.Select(t => t.JustAdded));
    });

    /// <summary>He talks about it for 45 minutes from now, also when the match was an hour ago. A new session folds it away.</summary>
    [Fact]
    public Task A_take_on_a_game_saved_late_holds_from_when_he_said_it() => Ui(async () =>
    {
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true, AskCoach = (_, _, _) => Task.FromResult("Fine."),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: true)),
        };
        clock = new(2026, 12, 17, 21, 7, 0);
        await vm.OnReplaySaved("a");
        Assert.IsType<TalkTake>(vm.Talk[^1]);
        clock = clock.AddMinutes(44); vm.Refresh();
        Assert.IsType<TalkTake>(vm.Talk[^1]);
        clock = clock.AddMinutes(2); vm.Refresh();
        Assert.IsType<TalkNow>(vm.Talk[^1]);
    });

    /// <summary>Nothing on file says when that evening started, so its first bubble does: a game from before it leaves the open pile open.</summary>
    [Fact]
    public Task An_open_pile_stays_open_when_a_late_game_becomes_its_first_bubble() => Ui(async () =>
    {
        DateTime now = new(2026, 12, 17, 20, 0, 0), before = now.AddDays(-1);
        var words = new InMemoryDebriefStore();
        for (var i = 0; i < 3; i++) words.Save(new QuestionDebrief(before.AddMinutes(i), $"Question {i}?", "Answer."));
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => now, GameRunning = true, Debriefs = words, AskCoach = (_, _, _) => Task.FromResult("Fine."),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(before.AddMinutes(-10), win: true)),
        };
        vm.Refresh();
        vm.OpenPiles();
        var pile = Assert.Single(vm.Talk.OfType<TalkSession>());
        await vm.OnReplaySaved("a");
        Assert.Same(pile, Assert.Single(vm.Talk.OfType<TalkSession>()));
        Assert.True(pile.Open);
        Assert.IsType<TalkTake>(vm.Talk[vm.Talk.IndexOf(pile) + 1]);
    });

    /// <summary>He is still writing about the last session when the next one starts: it stays open until the first bubble of the new one, then
    /// it folds, and what was coming is completed inside its pile.</summary>
    [Theory, InlineData("take"), InlineData("summary")]
    public Task A_session_he_is_still_writing_about_folds_at_the_next_ones_first_bubble(string coming) => Ui(async () =>
    {
        DateTime clock = new(2026, 12, 17, 20, 0, 0), start = clock;
        var words = new TaskCompletionSource<string>();
        var played = new DateTime(2026, 12, 17, 20, 24, 0);
        Action<string>? says = null;
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => start, GameRunning = true, Debriefs = new InMemoryDebriefStore(), TakeTimeout = TimeSpan.FromMinutes(1),
            AskCoach = (_, _, _) => coming == "take" ? words.Task : Task.FromResult("Fine."),
            AskSession = (_, soFar, _) => { says = soFar; return words.Task; },
            Analyze = (path, _) => path == "a" ? Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(played, win: true)) : new TaskCompletionSource<RocketLeagueMetrics?>().Task, // still being read
        };
        clock = new(2026, 12, 17, 20, 25, 0);
        var saved = vm.OnReplaySaved("a");
        for (var i = 0; i < 500 && vm.Talk.OfType<TalkTake>().LastOrDefault()?.Label is null; i++) await Task.Delay(5);
        if (coming == "summary") await saved;
        clock = clock.AddMinutes(1); vm.GameRunning = false;
        var bubble = coming == "take" ? vm.Talk.OfType<TalkTake>().Single() : (TalkItem)vm.Talk.OfType<TalkSummary>().Single();
        says?.Invoke("All of it, "); // a summary without a word yet is dropped, as before
        for (var i = 0; i < 500 && coming == "summary" && bubble.Text == ""; i++) await Task.Delay(5);
        Assert.False(bubble.Ready);

        clock = start = clock.AddMinutes(1); vm.GameRunning = true;
        Assert.Contains(bubble, vm.Talk);
        Assert.Empty(vm.Talk.OfType<TalkSession>());
        vm.Refresh();
        Assert.Contains(bubble, vm.Talk);

        clock = played.AddMinutes(21);
        _ = vm.OnReplaySaved("b");
        Assert.DoesNotContain(bubble, vm.Talk);
        var pile = Assert.Single(vm.Talk.OfType<TalkSession>());
        words.SetResult("All of it.");
        for (var i = 0; i < 500 && !bubble.Ready; i++) await Task.Delay(5);
        vm.ToggleSessionCommand.Execute(pile);
        Assert.Contains(bubble, vm.Talk);
        Assert.Equal(("All of it.", true, false, true), (bubble.Text, bubble.Ready, bubble.Typing, bubble.Old));
    });

    /// <summary>The app was started after the first match: Windows says when Rocket League started, so that match is of this session.</summary>
    [Fact]
    public Task A_match_from_before_the_app_was_opened_is_of_this_session() => Ui(async () =>
    {
        var clock = new DateTime(2026, 12, 17, 20, 10, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => new(2026, 12, 17, 20, 0, 0), GameRunning = true, AskCoach = (_, _, _) => Task.FromResult("Fine."),
            AskSession = (_, _, _) => Task.FromResult("One win."), Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: true)),
        };
        await vm.OnReplaySaved("a");
        Assert.False(Assert.Single(vm.Talk.OfType<TalkTake>()).Old);
        Assert.Empty(vm.Talk.OfType<TalkSession>());
        Assert.Equal("20:07", vm.Replays[0].Time);
        vm.GameRunning = false;
        Assert.Equal(1, vm.Summary!.Games);
    });

    /// <summary>Tuesday's win, saved from match history during tonight's session.</summary>
    [Fact]
    public Task An_old_game_saved_tonight_is_on_the_list_but_not_in_tonights_summary() => Ui(async () =>
    {
        (DateTime At, bool Win)[] played = [(new(2026, 12, 17, 20, 7, 0), true), (new(2026, 12, 17, 20, 24, 0), false), (new(2026, 12, 15, 20, 29, 0), true), (new(2026, 12, 17, 20, 16, 0), false)];
        var games = played.Select(p => DashboardFixture.Game(p.At, p.Win)).ToArray();
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var words = new InMemoryDebriefStore();
        SessionVsUsual? asked = null;
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true, Debriefs = words, AskCoach = (_, _, _) => Task.FromResult("Fine."),
            AskSession = (s, _, _) => { asked = s; return Task.FromResult("One win, two losses."); },
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(games[int.Parse(path, CultureInfo.InvariantCulture)]),
        };
        for (var i = 0; i < games.Length; i++)
        {
            clock = i < 2 ? played[i].At : new(2026, 12, 17, 20, 40 + i, 0);
            await vm.OnReplaySaved(i.ToString(CultureInfo.InvariantCulture));
            Assert.Equal("Fine.", vm.Latest!.Take); // he has his say about the old one too
            Assert.StartsWith(i switch { 0 => "1 replay this session", 1 or 2 => "2 replays this session", _ => "3 replays this session" }, vm.Status); // the third is the old one
        }

        Assert.Equal(["20:24", "20:16", "20:07", "Tue 20:29"], vm.Replays.Select(r => r.Time)); // as they were played, newest first
        Assert.Equal([.. new[] { 0, 1, 3 }.Select(i => games[i].File).Order()], vm.Facts().Session.Select(g => g.File).Order());

        vm.GameRunning = false;
        Assert.Equal((1, 2), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Same(vm.Summary, asked);
        Assert.Equal([true, false, false], vm.SummaryDots.Select(d => d.Win)); // in the order played
        var kept = Assert.Single(words.Sessions());
        Assert.Equal((1, 2), (kept.Wins, kept.Losses));
        Assert.Equal([games[0].File, games[3].File, games[1].File], kept.Files);
        Assert.Equal(4, vm.Replays.Count);
    });

    /// <summary>"n replays this session" on screen is the record's number: no old game, none saved twice, none that could not be read.</summary>
    [Fact]
    public Task The_status_line_counts_the_games_of_the_record() => Ui(async () =>
    {
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var (tonight, old) = (DashboardFixture.Game(clock.AddMinutes(7), win: true), DashboardFixture.Game(clock.AddDays(-2), win: false));
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true, AskCoach = (_, _, _) => Task.FromResult("Fine."), AskSession = (_, _, _) => Task.FromResult("A win."),
            Analyze = (path, _) => Task.FromResult(path switch { "tonight" => tonight, "old" => old, "twice" => tonight with { File = "twice" }, _ => (RocketLeagueMetrics?)null }),
        };
        var shown = ""; // what a binding has
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Status)) shown = vm.Status; };
        clock = clock.AddMinutes(8);
        foreach (var path in (string[])["tonight", "old", "twice", "unreadable"])
        {
            await vm.OnReplaySaved(path);
            Assert.StartsWith("1 replay this session", shown);
            clock = clock.AddMinutes(1);
        }
        vm.GameRunning = false;
        Assert.Equal(1, vm.Summary!.Games);
    });

    /// <summary>Only old games were saved tonight: there is no session to sum up.</summary>
    [Fact]
    public Task A_night_of_only_old_games_has_no_summary() => Ui(async () =>
    {
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var words = new InMemoryDebriefStore();
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true, Debriefs = words, AskCoach = (_, _, _) => Task.FromResult("Fine."), AskSession = (_, _, _) => throw new InvalidOperationException("asked"),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(new(2026, 12, 15, 20, 29, 0), win: true)),
        };
        clock = clock.AddMinutes(10);
        await vm.OnReplaySaved("a");
        vm.GameRunning = false;
        Assert.False(vm.HasSummary);
        Assert.Empty(words.Sessions());
        Assert.Equal("Tue 20:29", Assert.Single(vm.Replays).Time);
    });

    /// <summary>Without an AI the newest save asks for one, also when its match was played before the others.</summary>
    [Fact]
    public Task Without_an_ai_the_late_game_is_the_one_that_asks_for_it() => Ui(async () =>
    {
        DateTime[] played = [new(2026, 12, 17, 20, 24, 0), new(2026, 12, 17, 20, 16, 0)];
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var vm = new MainViewModel(new Settings())
        {
            Clock = () => clock, GameRunning = true,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(played[int.Parse(path, CultureInfo.InvariantCulture)], win: true)),
        };
        clock = clock.AddMinutes(30);
        await vm.OnReplaySaved("0");
        await vm.OnReplaySaved("1");
        Assert.Equal([TakeState.None, TakeState.NoKey], vm.Replays.Select(r => r.TakeState));
    });

    /// <summary>The same match saved again says so on the list; the conversation never calls it a game that was added.</summary>
    [Fact]
    public Task A_match_saved_twice_is_no_late_game() => Ui(async () =>
    {
        var game = DashboardFixture.Game(new(2026, 12, 17, 20, 7, 0), win: true);
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameRunning = true, AskCoach = (_, _, _) => Task.FromResult("Fine."),
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(path == "1" ? DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: true) : game with { File = path }),
        };
        List<string> lines = [];
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.LateLine)) lines.Add(vm.LateLine); };
        clock = clock.AddMinutes(30);
        foreach (var path in new[] { "0", "1", "2" }) { clock = clock.AddMinutes(1); await vm.OnReplaySaved(path); }
        Assert.Contains(vm.Replays, r => r.Duplicate);
        Assert.Empty(lines);
        Assert.Equal(["20:07", "20:24"], vm.Talk.OfType<TalkTake>().Select(t => t.Label!.When));
    });

    /// <summary>Old games a scan reads into the history say nothing in the chat, and are no late saves.</summary>
    [Fact]
    public void A_folder_of_old_games_read_by_a_scan_stays_out_of_the_chat()
    {
        var clock = new DateTime(2026, 12, 17, 20, 0, 0);
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" }) { Clock = () => clock, GameRunning = true };
        for (var i = 0; i < 97; i++) vm.History.Add(DashboardFixture.Game(clock.AddDays(-3).AddHours(-i), win: true), clock.ToUniversalTime());
        vm.Refresh();
        vm.CatchUp();
        Assert.Empty(vm.Talk.OfType<TalkTake>());
        Assert.False(vm.HasLateLine);
    }

    /// <summary>The header date names no time zone; the match's start, always UTC, tells which one it is.</summary>
    [Theory]
    [InlineData("2027-01-02 00-29-40", "2027-01-01 23:21", "2027-01-02 00-29-40")] // local already: stays
    [InlineData("2027-01-01 23-29-40", "2027-01-01 23:21", "2027-01-02 00-29-40")] // UTC: an hour on, and over midnight
    [InlineData("2026-07-10 19-10-00", "2026-07-10 19:02", "2026-07-10 21-10-00")] // UTC in summer: two hours
    [InlineData("2026-07-10 21-10-00", "2026-07-10 19:02", "2026-07-10 21-10-00")]
    [InlineData("2026-10-25 01-05-00", "2026-10-25 00:56", "2026-10-25 02-05-00")] // UTC, the clocks went back during the match
    [InlineData("2026-10-25 02-05-00", "2026-10-25 00:56", "2026-10-25 02-05-00")] // local, the same match
    [InlineData("2026-03-29 03-04-00", "2026-03-29 00:56", "2026-03-29 03-04-00")] // local, the clocks went forward during it
    [InlineData("2026-03-29 01-04-00", "2026-03-29 00:56", "2026-03-29 03-04-00")] // UTC, the same match
    [InlineData("2026-10-25 02-05-00", "2026-10-25 00:02", "2026-10-25 02-05-00")] // local, in the hour that comes twice
    [InlineData("2027-01-01 15-00-00", "2027-01-01 23:21", "2027-01-01 15-00-00")] // saved in another time zone: nothing fits
    [InlineData("", "2027-01-01 23:21", "")]
    public void A_header_date_is_read_as_what_fits_the_start_of_the_match(string date, string startUtc, string local) =>
        Assert.Equal(local, ReplayDate.Local(date, Epoch(startUtc), Warsaw));

    /// <summary>Six games of one real night in Warsaw, to the minute: three saved from match history carried UTC, three saved right away local time.</summary>
    [Theory]
    [InlineData("2027-01-01 22-18-00", "2027-01-01 22:11", "2027-01-01 23-18-00")]
    [InlineData("2027-01-01 22-39-00", "2027-01-01 22:32", "2027-01-01 23-39-00")]
    [InlineData("2027-01-01 23-29-00", "2027-01-01 23:22", "2027-01-02 00-29-00")]
    [InlineData("2027-01-01 23-53-00", "2027-01-01 22:46", "2027-01-01 23-53-00")]
    [InlineData("2027-01-02 00-18-00", "2027-01-01 23:11", "2027-01-02 00-18-00")]
    [InlineData("2027-01-02 00-22-00", "2027-01-01 23:18", "2027-01-02 00-22-00")]
    public void A_real_night_comes_out_right(string date, string startUtc, string local) => Assert.Equal(local, ReplayDate.Local(date, Epoch(startUtc), Warsaw));

    [Fact]
    public void Other_zones_and_replays_without_a_start()
    {
        Assert.Equal("2027-01-01 18-29-00", ReplayDate.Local("2027-01-01 23-29-00", Epoch("2027-01-01 23:21"), NewYork));
        Assert.Equal("2027-01-01 18-29-00", ReplayDate.Local("2027-01-01 18-29-00", Epoch("2027-01-01 23:21"), NewYork));
        Assert.Equal("2027-01-01 23-29-00", ReplayDate.Local("2027-01-01 23-29-00", Epoch("2027-01-01 23:21"), London)); // the same in both
        Assert.Equal("2027-01-01 23-29-00", ReplayDate.Local("2027-01-01 23-29-00", null, Warsaw));
        Assert.Equal("2027-01-01 23-29-00", ReplayDate.Local("2027-01-01 23-29-00", 0, Warsaw));
    }

    /// <summary>Fails before the fix wherever local time is not UTC: the date went in as it was.</summary>
    [Fact]
    public void The_analyzer_gives_a_utc_date_in_local_time()
    {
        var ended = new DateTime(2027, 1, 1, 23, 29, 40, DateTimeKind.Utc);
        var replay = new FakeReplay().Dated("2027-01-01 23-29-40", new DateTimeOffset(ended.AddMinutes(-8)).ToUnixTimeSeconds())
            .Player(1, "me", 0).Player(2, "mate", 0).Ball(0, 0).Car(1, 0, 0).Car(2, 500, 0).Frame(0).Ball(0, 0).Car(1, 10, 0).Car(2, 510, 0).Frame(0.1);
        Assert.Equal(ended.ToLocalTime(), Dashboard.PlayedAt(ReplayAnalyzer.Analyze(replay.Build(), "late.replay", FakeReplay.Me)!));
    }

    /// <summary>He is still writing about a game of the last session, which has left the list, when another player is picked: nothing of it comes back.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task Changing_the_player_cancels_a_take_still_written_in_a_pile(bool fails) => Ui(async () =>
    {
        DateTime clock = new(2026, 12, 17, 20, 0, 0), start = clock;
        var words = new TaskCompletionSource<string>();
        var store = new InMemoryDebriefStore();
        store.SetPlayer("one");
        Action<string> says = _ => { };
        var asked = 0;
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => start, GameRunning = true, Debriefs = store, TakeTimeout = TimeSpan.FromMinutes(1), AskSession = (_, _, _) => Task.FromResult("A win."),
            AskCoach = (_, soFar, _) => { if (asked++ > 0) return Task.FromResult("Second."); says = soFar; return words.Task; },
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(path == "a" ? new(2026, 12, 17, 20, 24, 0) : new(2026, 12, 17, 20, 40, 0), win: true)),
        };
        clock = new(2026, 12, 17, 20, 25, 0);
        _ = vm.OnReplaySaved("a");
        for (var i = 0; i < 500 && asked == 0; i++) await Task.Delay(5);
        clock = clock.AddMinutes(1); vm.GameRunning = false;
        clock = start = clock.AddMinutes(1); vm.GameRunning = true;
        clock = new(2026, 12, 17, 20, 41, 0);
        await vm.OnReplaySaved("b");
        Assert.DoesNotContain(vm.Replays, r => r.Path == "a");
        Assert.Single(vm.Talk.OfType<TalkSession>()); // it waits in its pile

        store.SetPlayer("another");
        await vm.OnPlayerChanged();
        Assert.Empty(vm.Talk.OfType<TalkSession>());
        says("The old player's words");
        if (fails) words.SetException(new CoachTakeException(TakeState.Failed)); else words.SetResult("The old player's words.");
        for (var i = 0; i < 40; i++) await Task.Delay(5);
        vm.Refresh();
        vm.OpenPiles();
        Assert.DoesNotContain(vm.Talk, t => t.Text.Contains("old player"));
        Assert.Empty(vm.Talk.OfType<TalkSession>());
        Assert.DoesNotContain(store.Games(), g => g.Take?.Contains("old player") == true);
    });

    /// <summary>The AI breaks off a take whose session is folded and whose game left the list: its bubble stays, with what happened.</summary>
    [Fact]
    public Task A_take_that_breaks_off_in_its_pile_says_so() => Ui(async () =>
    {
        DateTime clock = new(2026, 12, 17, 20, 0, 0), start = clock;
        var words = new TaskCompletionSource<string>();
        var asked = 0;
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => start, GameRunning = true, Debriefs = new InMemoryDebriefStore(), TakeTimeout = TimeSpan.FromMinutes(1), AskSession = (_, _, _) => Task.FromResult("A win."),
            AskCoach = (_, _, _) => asked++ > 0 ? Task.FromResult("Second.") : words.Task,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(path == "a" ? new(2026, 12, 17, 20, 24, 0) : new(2026, 12, 17, 20, 40, 0), win: true)),
        };
        clock = new(2026, 12, 17, 20, 25, 0);
        _ = vm.OnReplaySaved("a");
        for (var i = 0; i < 500 && asked == 0; i++) await Task.Delay(5);
        clock = clock.AddMinutes(1); vm.GameRunning = false;
        clock = start = clock.AddMinutes(1); vm.GameRunning = true;
        clock = new(2026, 12, 17, 20, 41, 0);
        await vm.OnReplaySaved("b");
        vm.OpenPiles();
        var bubble = vm.Talk.OfType<TalkTake>().Single(t => t.Old);
        words.SetException(new CoachTakeException(TakeState.Failed));
        for (var i = 0; i < 40; i++) await Task.Delay(5);
        vm.Refresh();
        Assert.Contains(bubble, vm.Talk);
        Assert.NotEqual("", bubble.Note);
    });

    /// <summary>The last session's replay is still being parsed when the next session's first game comes in: its bubble goes into the pile, and gets its words there.</summary>
    [Fact]
    public Task A_replay_still_being_parsed_folds_with_its_session() => Ui(async () =>
    {
        DateTime clock = new(2026, 12, 17, 20, 0, 0), start = clock;
        var parsed = new TaskCompletionSource<RocketLeagueMetrics?>();
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => start, GameRunning = true, Debriefs = new InMemoryDebriefStore(), TakeTimeout = TimeSpan.FromMinutes(1), AskSession = (_, _, _) => Task.FromResult("A win."),
            AskCoach = (_, _, _) => Task.FromResult("Fine."),
            Analyze = (path, _) => path == "a" ? parsed.Task : Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(new(2026, 12, 17, 20, 40, 0), win: true)),
        };
        clock = new(2026, 12, 17, 20, 25, 0);
        var saved = vm.OnReplaySaved("a");
        var bubble = vm.Talk.OfType<TalkTake>().Single();
        clock = clock.AddMinutes(1); vm.GameRunning = false;
        clock = start = clock.AddMinutes(1); vm.GameRunning = true;
        clock = new(2026, 12, 17, 20, 41, 0);
        await vm.OnReplaySaved("b");
        vm.OpenPiles();
        Assert.Contains(bubble, vm.Talk);
        Assert.True(bubble.Old && !bubble.Ready);
        parsed.SetResult(DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: true));
        await saved;
        Assert.Equal(("Fine.", true, true), (bubble.Text, bubble.Ready, bubble.Old));
        Assert.Contains(bubble, vm.Talk);
        Assert.Equal(2, vm.Talk.OfType<TalkTake>().Count());
    });

    /// <summary>The AI says "too many requests" for a take in a folded session: the countdown runs in its bubble, and the second try completes it.</summary>
    [Fact]
    public Task A_take_that_is_rate_limited_in_its_pile_counts_down_there() => Ui(async () =>
    {
        DateTime clock = new(2026, 12, 17, 20, 0, 0), start = clock;
        var (words, tick) = (new TaskCompletionSource<string>(), new TaskCompletionSource());
        var asked = 0;
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            Clock = () => clock, GameStartedAt = () => start, GameRunning = true, Debriefs = new InMemoryDebriefStore(), TakeTimeout = TimeSpan.FromMinutes(1), AskSession = (_, _, _) => Task.FromResult("A win."),
            AskCoach = (_, _, _) => ++asked switch { 1 => words.Task, 2 => Task.FromResult("Second."), _ => Task.FromResult("First, at last.") },
            Wait = (_, _) => tick.Task,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(path == "a" ? new(2026, 12, 17, 20, 24, 0) : new(2026, 12, 17, 20, 40, 0), win: true)),
        };
        async Task Until(Func<bool> done) { for (var i = 0; i < 500 && !done(); i++) await Task.Delay(5); }
        clock = new(2026, 12, 17, 20, 25, 0);
        _ = vm.OnReplaySaved("a");
        await Until(() => asked == 1);
        clock = clock.AddMinutes(1); vm.GameRunning = false;
        clock = start = clock.AddMinutes(1); vm.GameRunning = true;
        clock = new(2026, 12, 17, 20, 41, 0);
        await vm.OnReplaySaved("b");
        vm.OpenPiles();
        var bubble = vm.Talk.OfType<TalkTake>().Single(t => t.Old);
        words.SetException(new CoachTakeException(TakeState.RateLimited, TimeSpan.FromSeconds(2)));
        await Until(() => bubble.Note.Contains("2 s"));
        Assert.Equal("The AI says too many requests. Trying again in 2 s.", bubble.Note);
        Assert.Contains(bubble, vm.Talk);
        var first = tick; tick = new(); first.SetResult();
        await Until(() => bubble.Note.Contains("1 s"));
        Assert.Equal("The AI says too many requests. Trying again in 1 s.", bubble.Note);
        tick.SetResult();
        await Until(() => bubble.Ready);
        Assert.Equal(("First, at last.", true), (bubble.Text, bubble.Old));
        Assert.Contains(bubble, vm.Talk);
    });

    /// <summary>The conversation goes back 40 things, which can cut a session in two: its pile still has the session's own record, as its summary does.</summary>
    [Fact]
    public void A_pile_cut_by_the_limit_has_the_sessions_record()
    {
        DateTime mon = new(2026, 12, 14, 19, 0, 0), clock = new(2026, 12, 17, 20, 0, 0);
        var (words, h) = (new InMemoryDebriefStore(), GameHistory.InMemory());
        var gs = Enumerable.Range(0, 5).Select(i => DashboardFixture.Game(mon.AddMinutes(10 + 10 * i), i < 4)).ToList();
        foreach (var g in gs) { h.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime()); words.Save(new GameDebrief(g.File, Dashboard.PlayedAt(g)!.Value, g.Result, "W.")); }
        words.Save(new SessionDebrief(mon, mon.AddHours(1), [.. gs.Select(g => g.File)], 4, 1, "Four wins."));
        for (var i = 0; i < 19; i++) words.Save(new QuestionDebrief(new DateTime(2026, 12, 16, 22, 0, 0).AddMinutes(i), "Q?", "A."));
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" }) { Clock = () => clock, History = h, Debriefs = words, GameRunning = true, PlaySessions = [new(mon, mon.AddHours(1))] };
        vm.Refresh(); vm.OpenPiles();
        var pile = vm.Talk.OfType<TalkSession>().Single(s => s.Title == "Monday");
        Assert.Equal("4 W · 1 L", vm.Talk.OfType<TalkSummary>().Single().Record);
        Assert.Equal("4 W · 1 L", pile.Record);
    }
}
