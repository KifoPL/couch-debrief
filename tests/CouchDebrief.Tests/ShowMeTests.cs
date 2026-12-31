using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.ConcededTests;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;

namespace CouchDebrief.Tests;

/// <summary>"Show me" (issue #99): when a command may go out, what each state says, and the real client and app against a fake game.</summary>
[Collection(HeadlessUi.Name)]
public sealed class ShowMeTests : IDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(1); // a busy thread pool can take many seconds
    readonly string _root = Directory.CreateTempSubdirectory("cd-showme").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---- Is a match on? ----

    static readonly StatsApiEvent Opened = new(Kind.ReplayCreated, "", FileName: "x");
    /// <summary>The two start events, in the order the real game sends them for a replay.</summary>
    static StatsApiEvent[] Start(string guid) => [new(Kind.MatchInitialized, guid), new(Kind.MatchCreated, guid)];
    static StatsApiEvent Leave(string guid) => new(Kind.MatchDestroyed, guid);

    static MatchTracker Heard(bool justStarted, params StatsApiEvent[] news)
    {
        var t = new MatchTracker();
        t.Connected(justStarted);
        foreach (var n in news) t.On(n);
        return t;
    }

    [Fact]
    public void It_is_a_match_until_the_events_say_otherwise()
    {
        Assert.True(new MatchTracker().MayBeInMatch);
        Assert.True(Heard(false).MayBeInMatch); // connected to a game that was already running
        Assert.False(Heard(true).MayBeInMatch);
        Assert.True(Heard(true, Start("a")).MayBeInMatch);
        Assert.True(Heard(true, Start("")).MayBeInMatch); // offline too
        Assert.True(Heard(true, [.. Start("a"), new(Kind.MatchEnded, "a"), new(Kind.PodiumStart, "a")]).MayBeInMatch); // the score screen
        Assert.False(Heard(true, [.. Start("a"), Leave("a")]).MayBeInMatch);
        Assert.False(Heard(true, [.. Start(""), Leave("")]).MayBeInMatch);
        Assert.True(Heard(false, Leave("a")).MayBeInMatch); // the end of a match nobody named: "a" can be the next one, about to load
        Assert.False(Heard(false, new(Kind.PodiumStart, "a"), Leave("a")).MayBeInMatch);
        Assert.True(Heard(false, new StatsApiEvent(Kind.MatchEnded, "a")).MayBeInMatch);
        // The next match follows by itself: the end of the last one names the next one.
        Assert.True(Heard(true, [.. Start("a"), Leave("b")]).MayBeInMatch);
        Assert.True(Heard(true, [.. Start("a"), Leave("b"), new(Kind.MatchCreated, ""), new(Kind.MatchInitialized, "b")]).MayBeInMatch);
        Assert.False(Heard(true, [.. Start("a"), Leave("b"), new(Kind.MatchCreated, ""), new(Kind.MatchInitialized, "b"), Leave("b")]).MayBeInMatch);
        Assert.True(Heard(false, new(Kind.MatchEnded, "a"), Leave("b")).MayBeInMatch); // connected during the first one
        Assert.False(Heard(false, new(Kind.MatchEnded, "a"), Leave("a")).MayBeInMatch);
        Assert.True(Heard(true, [.. Start("a"), Leave("")]).MayBeInMatch);
        // During play it is a late event of another match, and the running one ends as usual.
        Assert.False(Heard(true, [.. Start("a"), Leave("other"), Leave("a")]).MayBeInMatch);
        Assert.False(Heard(true, [.. Start("a"), Leave("other"), new(Kind.MatchEnded, "a"), Leave("a")]).MayBeInMatch);

        var lost = Heard(true);
        lost.Lost();
        lost.Connected(justStarted: false);
        Assert.True(lost.MayBeInMatch);
        // The status can come after the first event: a match already seen stays.
        var late = new MatchTracker();
        late.On(new(Kind.MatchCreated, "a"));
        late.Connected(justStarted: true);
        Assert.True(late.MayBeInMatch);
    }

    [Fact]
    public void A_saved_replay_on_screen_is_no_match_and_a_real_one_after_it_is()
    {
        Assert.False(Heard(true, Opened).MayBeInMatch);
        StatsApiEvent[] replay = [Opened, .. Start("r"), Leave("r"), new(Kind.MatchCreated, "r")]; // with one jump
        Assert.False(Heard(true, replay).MayBeInMatch);
        Assert.False(Heard(true, [.. replay, Leave("r"), Opened, .. Start("other")]).MayBeInMatch);
        Assert.True(Heard(true, [.. replay, .. Start("live")]).MayBeInMatch);
        Assert.True(Heard(true, [.. replay, Leave("r"), .. Start("live")]).MayBeInMatch);
        Assert.True(Heard(true, [Opened, .. Start("")]).MayBeInMatch); // offline cannot be told apart

        // When a match may have run since before the connection, the replay proves nothing until it ends.
        Assert.True(Heard(false, Opened).MayBeInMatch);
        Assert.True(Heard(false, [Opened, .. Start("r")]).MayBeInMatch);
        Assert.False(Heard(false, [Opened, .. Start("r"), Leave("r"), .. Start("r")]).MayBeInMatch);
    }

    /// <summary>What the line under the list says: in a match, or not known.</summary>
    [Fact]
    public void Only_without_any_match_in_sight_it_cannot_tell()
    {
        Assert.True(Heard(false).CannotTell);
        Assert.True(Heard(false, Leave("a")).CannotTell);
        Assert.True(Heard(false, [Opened, .. Start("r")]).CannotTell);
        Assert.False(Heard(false, new StatsApiEvent(Kind.PodiumStart, "a")).CannotTell);
        Assert.False(Heard(false, Start("a")).CannotTell);
        Assert.False(Heard(false, [.. Start("a"), Leave("a")]).CannotTell);
        Assert.False(Heard(true).CannotTell);
    }

    /// <summary>With the match in the asked file known, only that one is the replay, however the guid is written.</summary>
    [Fact]
    public void Only_the_match_in_the_asked_file_is_the_replay()
    {
        static bool InMatch(string? match, string starts, string file = "x")
        {
            var t = new MatchTracker { Asked = (@"C:\Demos\x.replay", match) };
            t.Connected(justStarted: true);
            foreach (var n in (StatsApiEvent[])[new(Kind.ReplayCreated, "", FileName: file), .. Start(starts), Leave(starts), new(Kind.MatchCreated, starts)]) t.On(n);
            return t.MayBeInMatch;
        }
        Assert.False(InMatch("0AF1", "0AF1"));
        Assert.False(InMatch("0a-f1", "0AF1"));
        Assert.True(InMatch("0AF1", "0AF2"));
        Assert.False(InMatch(null, "0AF2"));
        Assert.False(InMatch("0AF1", "0AF2", file: "y")); // the player opened another one by hand
    }

    /// <summary>In case the game says ReplayCreated on saving too.</summary>
    [Fact]
    public void Saving_a_match_is_still_a_match()
    {
        Assert.True(Heard(true, [.. Start("a"), Opened]).MayBeInMatch);
        Assert.True(Heard(true, [.. Start("a"), Opened, .. Start("a")]).MayBeInMatch);
        Assert.True(Heard(true, [.. Start("a"), Opened, Leave("a"), .. Start("b")]).MayBeInMatch);
        Assert.True(Heard(true, [.. Start("a"), Leave("a"), Opened, .. Start("b")]).MayBeInMatch); // written on leaving
    }

    // ---- The analyzer's start frame ----

    static int? StartOf(FakeReplay r, int goal = 0) => ReplayAnalyzer.Analyze(r.Build(), "x", FakeReplay.Me)!.ConcededMoments![goal].StartFrame;
    static FakeReplay Players() => new FakeReplay(1).Player(1, "me", 0).Player(2, "a", 1).Car(1, 0, -2000).Car(2, 0, 2000);

    [Fact]
    public void Watching_starts_five_seconds_before_the_goal()
    {
        var r = Players().Ball(0, 0).Frame(100, delta: 0);
        for (var t = 1; t < 20; t++) r.Ball(0, 100 * t).Frame(100 + t);
        Assert.Equal(15, StartOf(r.Goal(1).Frame(120)));
    }

    [Fact]
    public void Watching_never_starts_before_that_goals_own_kickoff()
    {
        var r = Players().Ball(0, 0).Frame(0, delta: 0).Ball(0, 500).Frame(1).Goal(1).Frame(2) // frame 2
            .Ball(0, 5000).Frame(3)          // still the goal just scored
            .Ball(0, 0).Frame(4).Frame(5)    // frame 4: put on the spot, the countdown runs
            .Ball(0, 900).Frame(6).Goal(1).Frame(7)
            .Ball(0, 0).Frame(8).Ball(0, 900).Frame(20).Ball(0, 0).Frame(21) // overtime: a kickoff that no goal announces
            .Ball(0, 900).Frame(22).Goal(1).Frame(23);
        Assert.Equal([0, 4, 10], Enumerable.Range(0, 3).Select(i => StartOf(r, i)!.Value));
        // No ball on the spot in the file: never before the goal that came first.
        Assert.Equal(2, StartOf(Players().Ball(0, 900).Frame(0, delta: 0).Goal(0).Frame(1).Frame(2).Goal(1).Frame(3)));
    }

    [Fact]
    public void The_file_names_its_match()
    {
        static string? Named(FakeReplay r) => ReplayAnalyzer.Analyze(r.Frame(0, delta: 0).Goal(1).Frame(1).Build(), "x", FakeReplay.Me)!.MatchGuid;
        Assert.Equal("0AF1", Named(Players().Match("0AF1")));
        Assert.Equal("0AF1", Named(Players().Match("").Match("0AF1", "MatchGUID")));
        Assert.Null(Named(Players().Match(7)));
        Assert.Null(Named(Players()));
    }

    // ---- What each state says ----

    static ConcededMoment[] Framed => [.. Four.Select((m, i) => m with { StartFrame = 1000 * (i + 1) })];

    /// <summary>A 1-4 loss whose replay file is there, with the reminder's live events on and the game connected.</summary>
    MainViewModel Vm(Func<string, int, string?, Task<OpenedReplay>>? open = null, ConcededMoment[]? moments = null, Settings? settings = null,
        Func<Settings, (StatsApiSetupResult, Settings)>? apply = null, Func<DateTime>? started = null)
    {
        var file = Path.Combine(_root, "a.replay");
        File.WriteAllText(file, "");
        var history = GameHistory.InMemory();
        history.Add(Game("1-4", moments ?? Framed, at: GoalFixture.Now.AddMinutes(-7)), DateTime.UtcNow);
        var vm = new MainViewModel(settings ?? new() { SaveReminder = true, SaveReminderAsked = true, AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, Clock = () => GoalFixture.Now, GameStartedAt = () => started?.Invoke() ?? GoalFixture.Now.AddMinutes(-41), ReplayPath = _ => file,
            OpenReplay = open ?? ((_, _, _) => Task.FromResult(OpenedReplay.Opened)), ApplySettings = apply ?? (s => (StatsApiSetupResult.Ok, s)),
        };
        vm.Refresh();
        vm.GameRunning = true;
        vm.StatsApi = StatsApiStage.Connected;
        return vm;
    }

    static IReadOnlyList<ConcededRow> Rows(MainViewModel vm) => Assert.Single(vm.Replays).ConcededRows;

    [Fact]
    public void One_goal_opens_at_a_time_and_a_second_click_does_nothing()
    {
        var asked = new List<(string, int)>();
        var game = new TaskCompletionSource<OpenedReplay>();
        var vm = Vm((path, frame, _) => { asked.Add((Path.GetFileName(path), frame)); return game.Task; });
        var rows = Rows(vm);
        Assert.All(rows, r => Assert.Equal((true, "Show me", "", true), (r.CanShow, r.ShowLabel, r.ShowNote, vm.ShowConcededCommand.CanExecute(r))));

        vm.ShowConcededCommand.Execute(rows[1]);
        vm.ShowConcededCommand.Execute(rows[1]);
        vm.ShowConcededCommand.Execute(rows[2]);
        Assert.Equal([("a.replay", 2000)], asked);
        Assert.Equal((true, "Opening", ""), (rows[1].Opening, rows[1].ShowLabel, rows[1].ShowNote));
        Assert.Equal([false, true, false, false], rows.Select(vm.ShowConcededCommand.CanExecute)); // the pressed one keeps the focus
        vm.InMatch = true; // the replay itself starts like a match
        Assert.False(vm.ShowMeWaits);
        vm.InMatch = false;

        game.SetResult(OpenedReplay.Opened);
        Assert.Equal(("Show me", "It's on in Rocket League."), (rows[1].ShowLabel, rows[1].ShowNote));
        Assert.All(rows, r => Assert.True(vm.ShowConcededCommand.CanExecute(r)));
        vm.ShowConcededCommand.Execute(rows[0]);
        Assert.Equal(["It's on in Rocket League.", "", "", ""], rows.Select(r => r.ShowNote)); // only the last one speaks
        vm.StatsApi = StatsApiStage.GameClosed;
        Assert.Equal("", rows[0].ShowNote);
    }

    [Theory]
    [InlineData(StatsApiStage.GameClosed, "Start Rocket League first.", "Show me")]
    [InlineData(StatsApiStage.NeedsRestart, "Restart Rocket League once, then this works.", "Show me")]
    [InlineData(StatsApiStage.NoAnswer, "Restart Rocket League once, then this works.", "Show me")]
    [InlineData(StatsApiStage.Connecting, "Rocket League didn't open the replay.", "Try again")]
    public void Without_a_connection_it_says_why_and_sends_nothing(StatsApiStage stage, string note, string label)
    {
        var vm = Vm((_, _, _) => throw new InvalidOperationException("sent"));
        vm.StatsApi = stage;
        var row = Rows(vm)[0];
        vm.ShowConcededCommand.Execute(row);
        Assert.Equal((note, label), (row.ShowNote, row.ShowLabel));
        vm.StatsApi = StatsApiStage.GameClosed;
        if (row.Show != ShowMeState.Failed) Assert.Equal("Start Rocket League first.", row.ShowNote); // it follows the game
        vm.StatsApi = StatsApiStage.Connected;
        if (row.Show != ShowMeState.Failed) Assert.Equal("", row.ShowNote);
    }

    [Fact]
    public void In_a_match_every_link_is_off_and_nothing_is_sent()
    {
        var vm = Vm((_, _, _) => throw new InvalidOperationException("sent"));
        vm.InMatch = true;
        Assert.True(vm.ShowMeWaits);
        foreach (var row in Rows(vm))
        {
            Assert.False(vm.ShowConcededCommand.CanExecute(row));
            vm.ShowConcededCommand.Execute(row);
            Assert.Equal(ShowMeState.Ready, row.Show);
        }
        Assert.Equal("You're in a match. Show me works again when it ends.", vm.ShowMeWaitsNote);
        vm.CannotTellMatch = true;
        Assert.Equal("Couch Debrief can't tell yet if you're in a match. Show me works after your next match ends.", vm.ShowMeWaitsNote);
        vm.InMatch = false;
        Assert.False(vm.ShowMeWaits);
        Assert.True(vm.ShowConcededCommand.CanExecute(Rows(vm)[0]));
    }

    [Theory]
    [InlineData(OpenedReplay.Failed, "Rocket League didn't open the replay.", "Try again", "Try again: show the goal at 0:41 in Rocket League")]
    [InlineData(OpenedReplay.AtStart, "It's on in Rocket League, from the start. This goal is at 0:41.", "Show me", "Show the goal at 0:41 in Rocket League")]
    [InlineData(OpenedReplay.Behind, "It's open in Rocket League. Switch to the game to watch.", "Show me", "Show the goal at 0:41 in Rocket League")]
    [InlineData(OpenedReplay.InMatch, "", "Show me", "Show the goal at 0:41 in Rocket League")]
    public void A_replay_that_did_not_open_at_the_goal(OpenedReplay opened, string note, string label, string name)
    {
        var vm = Vm((_, _, _) => Task.FromResult(opened));
        var row = Rows(vm)[0];
        vm.ShowConcededCommand.Execute(row);
        Assert.Equal((note, label, name), (row.ShowNote, row.ShowLabel, row.ShowName));
    }

    [Fact]
    public void A_replay_file_that_is_gone_says_so()
    {
        var vm = Vm((_, _, _) => throw new InvalidOperationException("sent"));
        File.Delete(Path.Combine(_root, "a.replay"));
        vm.ShowConcededCommand.Execute(Rows(vm)[0]);
        Assert.Equal("This replay is no longer in your replay folder.", Rows(vm)[0].ShowNote);
    }

    [Fact]
    public void A_game_from_an_old_cache_has_no_link()
    {
        var vm = Vm(moments: Four);
        Assert.All(Rows(vm), r => Assert.False(r.CanShow));
        Assert.False(vm.Replays[0].CanShowGoals);
        vm.ShowConcededCommand.Execute(Rows(vm)[0]);
        Assert.Equal(ShowMeState.Ready, Rows(vm)[0].Show);
    }

    /// <summary>The game's file changes only after the second yes, which comes after the words that say so.</summary>
    [Fact]
    public void Setting_it_up_asks_before_it_changes_the_games_file()
    {
        var applied = new List<Settings>();
        var result = StatsApiSetupResult.Locked;
        MainViewModel vm = null!;
        vm = Vm(settings: new(), apply: s =>
        {
            applied.Add(s);
            return (result, result == StatsApiSetupResult.Ok ? s : vm.Settings);
        });
        vm.StatsApi = StatsApiStage.GameClosed;
        var row = Rows(vm)[0];
        vm.ShowConcededCommand.Execute(row);
        Assert.Equal(("Rocket League needs one setting turned on first.", "Set it up"), (row.ShowNote, row.ShowAnswer));
        vm.AnswerShowMeCommand.Execute(row);
        Assert.Equal(("This changes one of Rocket League's settings files and keeps the rest of it.", "Turn it on", true), (row.ShowNote, row.ShowAnswer, row.Asking));
        Assert.Empty(applied);
        vm.LeaveShowMeCommand.Execute(row);
        Assert.Equal(("", false, 0), (row.ShowNote, vm.Settings.ShowMe, applied.Count));

        vm.ShowConcededCommand.Execute(row);
        vm.AnswerShowMeCommand.Execute(row);
        vm.AnswerShowMeCommand.Execute(row);
        Assert.True(Assert.Single(applied) is { ShowMe: true, SaveReminder: false });
        Assert.Equal(("Couldn't change TAStatsAPI.ini. Close Rocket League, then try again.", "Try again", false), (row.ShowNote, row.ShowAnswer, vm.Settings.ShowMe));
        result = StatsApiSetupResult.Ok;
        vm.AnswerShowMeCommand.Execute(row);
        Assert.True(vm.Settings.ShowMe);
        Assert.Equal(("Start Rocket League first.", ""), (row.ShowNote, row.ShowAnswer));
        vm.AnswerShowMeCommand.Execute(row); // nothing left to answer
        Assert.Equal(2, applied.Count);
    }

    [Fact]
    public void A_yes_to_the_reminder_answers_it_too()
    {
        var vm = Vm(settings: new());
        vm.ShowConcededCommand.Execute(Rows(vm)[0]);
        Assert.Equal(ShowMeState.NotSetUp, Rows(vm)[0].Show);
        vm.AnswerReminderCommand.Execute(true);
        Assert.Equal(ShowMeState.Ready, Rows(vm)[0].Show);
    }

    [Fact]
    public void Settings_can_take_it_back_and_keeps_a_yes_given_meanwhile()
    {
        Settings Saved(Settings opened, Settings now, bool? turn = null)
        {
            var vm = new SettingsViewModel(opened, () => now);
            Assert.Equal(opened.ShowMe, vm.ShowMeWas);
            if (turn is { } on) vm.ShowMe = on;
            Settings? saved = null;
            vm.Saved += s => saved = s;
            vm.SaveCommand.Execute(null);
            return saved!;
        }
        var yes = new Settings { ShowMe = true };
        Assert.True(Saved(yes, yes).ShowMe);
        Assert.False(Saved(yes, yes, turn: false).ShowMe);
        Assert.True(Saved(new(), yes).ShowMe);
        Assert.False(Saved(new(), new()).ShowMe);

        var path = Path.Combine(_root, "settings.json");
        yes.Save(path);
        Assert.Equal(yes, Settings.Load(path));
        File.WriteAllText(path, "{}");
        Assert.False(Settings.Load(path).ShowMe);
    }

    // ---- The app, its real client and a fake game ----

    const string File1 = "0A1B.replay";
    static string News(string name, string guid) => JsonSerializer.Serialize(new { Event = name, Data = new { MatchGuid = guid, WinnerTeamNum = 1 } });
    /// <summary>As the real game says it: a file name and a date, no match.</summary>
    static string On(string file) => JsonSerializer.Serialize(new { Event = "ReplayCreated", Data = new { FileName = file, Date = "2026-12-29 21-10" } });
    static string[] Begin(string guid) => [News("MatchInitialized", guid), News("MatchCreated", guid)];

    /// <summary>The app connected to a fake game that has just started, unless told otherwise.</summary>
    async Task Ui(Func<Rig, Task> test, bool justStarted = true, bool reminder = false)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await ScreenshotTests.Session.Dispatch(async () =>
        {
            MainWindow.Motion = false;
            var rig = new Rig(listener, _root, justStarted, reminder);
            try
            {
                rig.App._statsApi.Start(port);
                rig.Game = await listener.AcceptTcpClientAsync().WaitAsync(Patience);
                _ = rig.Play(rig.Game.GetStream());
                await rig.Until(() => rig.ToldConnected); // the row can say so a moment before the tracker has heard it
                await test(rig);
            }
            finally
            {
                rig.App._statsApi.Stop();
                rig.Game?.Dispose();
                MainWindow.Motion = true;
            }
            return true;
        }, CancellationToken.None);
    }

    sealed class Rig
    {
        public readonly CouchDebrief.App.App App;
        public readonly MainViewModel Vm;
        public readonly List<(Action Act, TimeSpan Wait)> Reminders = [];
        public readonly TcpListener Listener;
        public TcpClient? Game;
        public bool ToldConnected;
        readonly string _file;
        readonly List<(TaskCompletionSource Over, TimeSpan Wait)> _waits = [];
        readonly System.Collections.Concurrent.ConcurrentQueue<string> _sent = [];
        /// <summary>The game answers commands by itself, as the real one does. Off: the test says each event.</summary>
        public volatile bool Answers;

        public Rig(TcpListener listener, string root, bool justStarted, bool reminder, Func<CouchDebrief.App.App, MainViewModel>? make = null)
        {
            Listener = listener;
            _file = Path.Combine(root, File1);
            File.WriteAllText(_file, "");
            App = new()
            {
                SaveSettings = _ => true, After = (act, wait) => Reminders.Add((act, wait)), StatsApiSetup = _ => new(Path.Combine(root, "TAStatsAPI.ini")),
                PlayReminder = _ => Task.FromResult(ChimeResult.Played), Log = _ => { },
                GameWindow = null,
                GameStart = () => justStarted ? DateTime.Now : DateTime.Now.AddMinutes(-10),
                Wait = wait => { var over = new TaskCompletionSource(); _waits.Add((over, wait)); return over.Task; },
            };
            App._vm = Vm = make?.Invoke(App) ?? new(new() { ShowMe = true, SaveReminder = reminder, SaveReminderAsked = true }) { OpenReplay = App.OpenReplay, GameRunning = true };
            if (make is null) Vm.Replays.Add(new("20:30", "x") { Path = _file, Game = ConcededTests.Game("1-4", Framed) with { MatchGuid = "r" } });
            // As OnFrameworkInitializationCompleted wires them.
            App._statsApi.EventReceived += news => Dispatcher.UIThread.Post(() => App.OnStatsApiEvent(news));
            App._statsApi.StatusChanged += status => Dispatcher.UIThread.Post(() => { App.OnStatsApiStatus(status); ToldConnected |= status == StatsApiStatus.Connected; });
        }

        public ConcededRow Row => Vm.Replays[0].ConcededRows[0];
        public void Click() => Vm.ShowConcededCommand.Execute(Row);

        public async Task Until(Func<bool> done)
        {
            for (var since = DateTime.UtcNow; !done(); await Task.Delay(5))
                if (DateTime.UtcNow - since > Patience) throw new TimeoutException($"Row: {Row.Show}, sent: {string.Join(", ", _sent)}");
        }

        /// <summary>The game says this, and the app has heard all of it.</summary>
        public async Task Say(params string[] news)
        {
            var heard = 0;
            void Count(StatsApiEvent _) => Dispatcher.UIThread.Post(() => heard++);
            App._statsApi.EventReceived += Count;
            await Game!.GetStream().WriteAsync(Encoding.UTF8.GetBytes(string.Concat(news)));
            await Until(() => heard == news.Length);
            App._statsApi.EventReceived -= Count;
        }

        public async Task Pass(TimeSpan wait)
        {
            await Until(() => _waits.Any(w => w.Wait == wait));
            foreach (var w in _waits.Where(w => w.Wait == wait).ToList()) { _waits.Remove(w); w.Over.SetResult(); }
        }

        /// <summary>The game's side: a command counts only with its line end, and nothing is ever answered but by events.</summary>
        public async Task Play(NetworkStream stream)
        {
            var open = false;
            try
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                var line = new StringBuilder();
                var one = new char[1];
                while (await reader.ReadAsync(one).ConfigureAwait(false) == 1)
                {
                    if (one[0] != '\n') { line.Append(one[0]); continue; }
                    using var command = JsonDocument.Parse(line.ToString());
                    line.Clear();
                    var (name, data) = (command.RootElement.GetProperty("Command").GetString(), command.RootElement.GetProperty("Data"));
                    _sent.Enqueue($"{name} {data.GetRawText()}");
                    if (!Answers) continue;
                    if (name == "LoadReplay")
                    {
                        if (open) await Tell(News("MatchDestroyed", "r"));
                        await Task.Delay(30).ConfigureAwait(false);
                        await Tell(On(data.GetProperty("FileName").GetString()!));
                        await Task.Delay(30).ConfigureAwait(false);
                        await Tell(Begin("r"));
                        open = true;
                    }
                    else await Tell(News("MatchPaused", "r"), News("MatchDestroyed", "r"), News("MatchCreated", "r"), News("MatchUnpaused", "r"));
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }

            async Task Tell(params string[] news) => await stream.WriteAsync(Encoding.UTF8.GetBytes(string.Concat(news))).ConfigureAwait(false);
        }

        /// <summary>Everything the game took so far, once there are this many commands. A little wait shows one too many.</summary>
        public async Task<string[]> Sent(int commands)
        {
            await Until(() => _sent.Count >= commands);
            await Task.Delay(50);
            return [.. _sent];
        }
    }

    const string LoadIt = """LoadReplay {"FileName":"0A1B"}""", SeekIt = """SeekReplay {"Frame":1000}""";

    /// <summary>The first use, from the first press to the goal on screen: the setup needs a restart of the game, and the goal is still there after it.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task The_first_goal_opens_after_the_setup_and_a_restart_of_the_game(bool appRestarts)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        File.WriteAllText(Path.Combine(_root, "TAStatsAPI.ini"), $"[TAGame.MatchStatsExporter_TA]\nPort={((IPEndPoint)listener.LocalEndpoint).Port}\nPacketSendRate=0\n");
        await ScreenshotTests.Session.Dispatch(async () =>
        {
            DateTime? started = null;
            var (history, words) = (GameHistory.InMemory(), new InMemoryDebriefStore());
            Rig Launch(Settings settings)
            {
                var r = new Rig(listener, _root, true, false, app => new(settings)
                {
                    OpenReplay = app.OpenReplay, ApplySettings = app.ApplySettings, GameStartedAt = () => started, History = history, Debriefs = words,
                    ReplayPath = file => Path.Combine(_root, file),
                    Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(Game("1-4", Framed, at: DateTime.Now.AddMinutes(-2)) with { File = File1, MatchGuid = "r" }),
                }) { Answers = true };
                r.App.GameStart = () => started;
                r.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Settings)) r.App.SyncStatsApi(); };
                r.Vm.Restore();
                return r;
            }
            void Runs(Rig r, DateTime? since) // as the watcher in App.axaml.cs
            {
                started = since;
                r.Vm.GameRunning = since is not null;
                if (since is null) r.App.RepairStatsApi();
                r.App.SyncStatsApi();
            }

            var rig = Launch(new());
            try
            {
                Runs(rig, DateTime.Now.AddMinutes(-10));
                await rig.Vm.OnReplaySaved(Path.Combine(_root, File1));
                rig.Vm.Replays[0].ConcededOpen = true;
                rig.Click();
                rig.Vm.AnswerShowMeCommand.Execute(rig.Row);
                rig.Vm.AnswerShowMeCommand.Execute(rig.Row);
                Assert.Equal("Restart Rocket League once, then this works.", rig.Row.ShowNote);

                Runs(rig, null);
                Assert.Equal("Start Rocket League first.", rig.Row.ShowNote);
                if (appRestarts)
                {
                    rig.App._statsApi.Stop();
                    rig = Launch(rig.Vm.Settings);
                }

                await Task.Delay(20); // the game starts after the file changed, whatever the clock's step
                Runs(rig, DateTime.Now);
                Assert.Equal((true, 4), (rig.Vm.LastSession, Assert.Single(rig.Vm.Replays).ConcededRows.Count(r => r.CanShow)));
                Assert.Equal(!appRestarts, rig.Vm.Replays[0].ConcededOpen);
                Assert.Equal("", rig.Row.ShowNote);
                await rig.Until(() => rig.Vm.StatsApi == StatsApiStage.Connected);
                do // one from before the restart can still be in the line, closed
                {
                    rig.Game = await listener.AcceptTcpClientAsync().WaitAsync(Patience);
                    _ = rig.Play(rig.Game.GetStream());
                } while (listener.Pending());
                rig.Click();
                await rig.Until(() => rig.Row.Show != ShowMeState.Opening);
                Assert.Equal("It's on in Rocket League.", rig.Row.ShowNote);
                Assert.Equal([LoadIt, SeekIt], await rig.Sent(2));
            }
            finally
            {
                rig.App._statsApi.Stop();
                rig.Game?.Dispose();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory, InlineData("0A1B"), InlineData("0a1b.REPLAY"), InlineData(@"C:\Demos\0A1B.replay")]
    public Task It_loads_waits_for_the_replay_to_start_and_then_seeks(string name) => Ui(async rig =>
    {
        rig.Click();
        rig.Click(); // a double click
        Assert.Equal([LoadIt], await rig.Sent(1));
        Assert.Equal(ShowMeState.Opening, rig.Row.Show);
        await rig.Say(On(name));
        Assert.Equal([LoadIt], await rig.Sent(1)); // its match has not started: a live one could still come instead
        Assert.False(rig.Vm.InMatch);
        await rig.Say(Begin("r"));
        await rig.Until(() => rig.Row.Show == ShowMeState.Opened);
        Assert.Equal([LoadIt, SeekIt], await rig.Sent(2));
        await rig.Say(News("MatchDestroyed", "r"), News("MatchCreated", "r")); // what a jump sounds like
        Assert.Equal((false, ShowMeState.Opened), (rig.Vm.InMatch, rig.Row.Show));
    });

    /// <summary>One goal after another in the open replay, and then it plays to its end: no match, and nothing to save.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task Goal_after_goal_opens_and_the_save_reminder_stays_quiet(bool reminder) => Ui(async rig =>
    {
        rig.Answers = true;
        for (var i = 1; i <= 3; i++)
        {
            rig.Click();
            await rig.Until(() => rig.Row.Show != ShowMeState.Opening);
            Assert.Equal(ShowMeState.Opened, rig.Row.Show);
            Assert.Equal(Enumerable.Repeat<string[]>([LoadIt, SeekIt], i).SelectMany(c => c), await rig.Sent(2 * i));
            Assert.False(rig.Vm.InMatch);
        }
        await rig.Say(News("MatchEnded", "r"), News("MatchDestroyed", "r"));
        foreach (var (act, _) in rig.Reminders.ToList()) act();
        Assert.Equal(ReminderShows.Nothing, rig.Vm.Reminder);
        Assert.False(rig.Vm.InMatch);

        await rig.Say([.. Begin("m"), News("MatchEnded", "m")]); // a real one still counts
        Assert.True(rig.Vm.InMatch);
        foreach (var (act, _) in rig.Reminders.ToList()) act();
        Assert.Equal(reminder ? ReminderShows.SaveIt : ReminderShows.Nothing, rig.Vm.Reminder);
    }, reminder: reminder);

    [Fact]
    public Task A_replay_opened_from_somewhere_else_is_not_ours() => Ui(async rig =>
    {
        rig.Click();
        await rig.Say([On("other"), .. Begin("o")]);
        Assert.False(rig.Vm.InMatch);
        await rig.Pass(ReplayOpener.OpenTimeout);
        await rig.Until(() => rig.Row.Show == ShowMeState.Failed);
        Assert.Equal([LoadIt], await rig.Sent(1));
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task A_replay_that_never_starts_fails_after_a_while(bool created) => Ui(async rig =>
    {
        rig.Click();
        if (created) await rig.Say(On("0A1B"));
        await rig.Pass(ReplayOpener.OpenTimeout);
        await rig.Until(() => rig.Row.Show == ShowMeState.Failed);
        Assert.Equal([LoadIt], await rig.Sent(1));
    });

    /// <summary>A match instead of the replay; a match in which our file is named after all; an offline match, which could be either.</summary>
    [Theory, InlineData("live"), InlineData("live, then named"), InlineData("offline after named"), InlineData("live after named"), InlineData("live after named, its guid late")]
    public Task A_match_that_starts_while_a_replay_is_opening_gets_no_command(string what) => Ui(async rig =>
    {
        var guid = what == "offline after named" ? "" : "live";
        rig.Click();
        await rig.Say(what switch
        {
            "live" => Begin(guid),
            "live, then named" => [.. Begin(guid), On("0A1B"), .. Begin(guid)],
            "offline after named" or "live after named" => [On("0A1B"), .. Begin(guid)],
            _ => [On("0A1B"), News("MatchCreated", ""), News("MatchInitialized", guid)],
        });
        await rig.Until(() => rig.Row.Show == ShowMeState.Ready); // at once: there is nothing left to wait for
        Assert.True(rig.Vm.ShowMeWaits);
        rig.Click();
        Assert.Equal([LoadIt], await rig.Sent(1));

        // Out of the match, "Show me" works at once, also when the game names files it saves on leaving.
        await rig.Say(News("MatchDestroyed", guid));
        Assert.False(rig.Vm.ShowMeWaits);
        rig.Answers = true;
        rig.Click();
        await rig.Until(() => rig.Row.Show == ShowMeState.Opened);
        Assert.Equal([LoadIt, LoadIt, SeekIt], await rig.Sent(3));
    });

    /// <summary>"View now" in the game's "Replay saved" box: the match just left comes back as a replay, and the next live one is a match.</summary>
    [Fact]
    public Task View_now_on_the_score_screen_turns_the_links_on() => Ui(async rig =>
    {
        await rig.Say([.. Begin("m"), News("MatchEnded", "m")]);
        rig.App.Remind(r => r.FileLanded(DateTime.UtcNow));
        await rig.Say([News("MatchDestroyed", "m"), On("saved"), .. Begin("m")]);
        Assert.False(rig.Vm.InMatch);
        foreach (var (act, _) in rig.Reminders.ToList()) act();
        rig.Reminders.Clear();
        Assert.Equal(ReminderShows.Nothing, rig.Vm.Reminder);

        rig.Answers = true;
        rig.Click();
        await rig.Until(() => rig.Row.Show == ShowMeState.Opened);

        await rig.Say([News("MatchDestroyed", "r"), .. Begin("live"), News("MatchEnded", "live")]);
        Assert.True(rig.Vm.InMatch);
        foreach (var (act, _) in rig.Reminders.ToList()) act();
        Assert.Equal(ReminderShows.SaveIt, rig.Vm.Reminder);
    }, reminder: true);

    /// <summary>A live match could pass for the replay then, so nothing goes out after LoadReplay.</summary>
    [Fact]
    public Task A_file_that_does_not_name_its_match_opens_without_a_jump() => Ui(async rig =>
    {
        rig.Vm.Replays[0].Game = ConcededTests.Game("1-4", Framed);
        rig.Answers = true;
        rig.Click();
        await rig.Until(() => rig.Row.Show == ShowMeState.OpenedAtStart);
        Assert.Equal([LoadIt], await rig.Sent(1));
        Assert.False(rig.Vm.InMatch);
    });

    /// <summary>A command on the score screen would throw the player out of the match without asking, and the next match can follow by itself.</summary>
    [Fact]
    public Task Nothing_goes_out_on_the_score_screen_or_in_the_match_that_follows() => Ui(async rig =>
    {
        foreach (var news in (string[][])[[.. Begin("a"), News("MatchEnded", "a")], [News("PodiumStart", "a")], [News("MatchDestroyed", "b")],
            [News("MatchCreated", "")], [News("MatchInitialized", "b")], [News("MatchEnded", "b")]])
        {
            await rig.Say(news);
            Assert.True(rig.Vm.ShowMeWaits);
            rig.Click();
        }
        Assert.Empty(await rig.Sent(0));
        await rig.Say(News("MatchDestroyed", "b"));
        Assert.False(rig.Vm.ShowMeWaits);
        rig.Click();
        Assert.Equal([LoadIt], await rig.Sent(1));
    });

    [Fact]
    public Task A_game_that_was_already_running_counts_as_a_match_until_one_ends() => Ui(async rig =>
    {
        Assert.True(rig.Vm.ShowMeWaits);
        rig.Click();
        Assert.Empty(await rig.Sent(0));
        Assert.StartsWith("Couch Debrief can't tell", rig.Vm.ShowMeWaitsNote);
        await rig.Say(News("MatchDestroyed", "b"), News("MatchCreated", "")); // the next one loads by itself, or the player left: no telling
        Assert.True(rig.Vm.ShowMeWaits);
        await rig.Say(News("MatchInitialized", "b"));
        Assert.StartsWith("You're in a match", rig.Vm.ShowMeWaitsNote);
        await rig.Say(News("MatchEnded", "b"), News("MatchDestroyed", "b"));
        Assert.False(rig.Vm.ShowMeWaits);
        rig.Click();
        Assert.Equal([LoadIt], await rig.Sent(1));
    }, justStarted: false);

    [Theory, InlineData(true), InlineData(false)]
    public Task A_lost_connection_midway_fails_at_once(bool replayCame) => Ui(async rig =>
    {
        rig.Click();
        Assert.Equal([LoadIt], await rig.Sent(1));
        if (replayCame) await rig.Say(On("0A1B"));
        rig.Game!.Dispose();
        await rig.Until(() => rig.Row.Show == ShowMeState.Failed);
        Assert.NotEqual(StatsApiStage.Connected, rig.Vm.StatsApi);
    });

    // ---- In the window ----

    static Task Still(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static void Settle(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    static List<Button> Links(Window w) => [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("showme") && b.IsEffectivelyVisible)];

    [Fact]
    public Task Every_state_renders_at_both_widths() => Still(() =>
    {
        var never = new TaskCompletionSource<OpenedReplay>().Task;
        (string Name, Func<MainViewModel> Make)[] stages =
        [
            ("00-ready", () => Vm()), ("01-opening", () => Vm((_, _, _) => never)), ("02-opened", () => Vm()), ("03-not-enabled", () => Vm(settings: new() { AiModel = "x", AiKeyProtected = "x" })),
            ("03b-asking", () => Vm(settings: new() { AiModel = "x", AiKeyProtected = "x" })),
            ("04-needs-restart", () => { var vm = Vm(); vm.StatsApi = StatsApiStage.NeedsRestart; return vm; }),
            ("05-game-closed", () => { var vm = Vm(); vm.StatsApi = StatsApiStage.GameClosed; return vm; }),
            ("02b-opened-at-start", () => Vm((_, _, _) => Task.FromResult(OpenedReplay.AtStart))),
            ("02c-opened-behind", () => Vm((_, _, _) => Task.FromResult(OpenedReplay.Behind))),
            ("06-in-match", () => { var vm = Vm(); vm.InMatch = true; return vm; }), ("06b-cannot-tell", () => { var vm = Vm(); vm.CannotTellMatch = vm.InMatch = true; return vm; }),
            ("07-failed", () => Vm((_, _, _) => Task.FromResult(OpenedReplay.Failed))),
            ("08-file-gone", () => { var vm = Vm(); File.Delete(Path.Combine(_root, "a.replay")); return vm; }),
        ];
        foreach (var (name, make) in stages)
            foreach (var width in new[] { 960, 720 })
            {
                var vm = make();
                vm.DashboardOpen = true;
                var row = Rows(vm)[0];
                if (name != "00-ready") vm.ShowConcededCommand.Execute(row);
                if (name == "03b-asking") vm.AnswerShowMeCommand.Execute(row);
                vm.Replays[0].ConcededOpen = true;
                var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"{name} {width}");
                vm.SeeConcededCommand.Execute(null);
                Settle(w);
                Assert.Equal(4, Links(w).Count);
                Assert.Equal(name.StartsWith("06"), w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == vm.ShowMeWaitsNote && t.IsEffectivelyVisible));
                Assert.Equal(name == "01-opening" ? 1 : name.StartsWith("06") ? 0 : 4, Links(w).Count(b => b.IsEffectivelyEnabled));
                ScreenshotTests.Keep(w, $"showme-{name}-{width}x680");
                w.Close();
            }
    });

    /// <summary>Right after the game starts: the last session's games, under their own name, with the open list still open.</summary>
    [Fact]
    public Task The_last_session_stays_on_screen_when_the_game_starts() => Still(() =>
    {
        foreach (var width in new[] { 960, 720 })
            foreach (var full in new[] { false, true })
            {
                var started = GoalFixture.Now.AddMinutes(-41);
                var vm = Vm(started: () => started);
                vm.GameRunning = false;
                vm.StatsApi = StatsApiStage.GameClosed;
                started = GoalFixture.Now;
                vm.Replays[0].ConcededOpen = true;
                vm.DashboardOpen = true;
                void Start() { vm.GameRunning = true; vm.StatsApi = StatsApiStage.Connected; }
                if (full) Start(); // sized for what is on it
                var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, full, $"game started {width}");
                if (!full) Start();
                if (!full) w.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Classes.Contains("disclose")).BringIntoView();
                Settle(w);
                Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Last session" && t.IsEffectivelyVisible);
                Assert.Equal(4, Links(w).Count(b => b.IsEffectivelyEnabled));
                ScreenshotTests.Keep(w, $"game-just-started-{width}{(full ? "-full" : "x680")}");
                w.Close();
            }
    });

    [Fact]
    public Task The_link_and_the_setup_work_by_keyboard_and_say_what_they_do() => Still(() =>
    {
        var vm = Vm(settings: new() { AiModel = "x", AiKeyProtected = "x" });
        vm.Replays[0].ConcededOpen = true;
        vm.DashboardOpen = true;
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        w.Activate();
        Settle(w);
        object? Focused() => (w.FocusManager!.GetFocusedElement() as Button)?.Content;
        void Press(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            w.KeyPressQwerty(key, with);
            w.KeyReleaseQwerty(key, with);
            Settle(w);
        }
        Assert.Equal(["Show the goal at 0:41 in Rocket League", "Show the goal at 2:13 in Rocket League", "Show the goal at 3:34 in Rocket League", "Show the goal at 4:57 in Rocket League"],
            Links(w).Select(b => ControlAutomationPeer.CreatePeerForElement(b).GetName()));

        for (var i = 0; i < 30 && Focused() as string != "Show me"; i++) Press(PhysicalKey.Tab);
        var link = Links(w)[0];
        Assert.Same(link, w.FocusManager!.GetFocusedElement());
        Press(PhysicalKey.Space);
        Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("Set it up", Focused());
        Press(PhysicalKey.Space);
        Assert.False(vm.Settings.ShowMe);
        Assert.Equal("Turn it on", Focused());
        Press(PhysicalKey.Tab);
        Assert.Equal("Not now", Focused());
        Press(PhysicalKey.Space);
        Assert.Same(link, w.FocusManager.GetFocusedElement()); // the answer took its links away
        Press(PhysicalKey.Space);
        Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Press(PhysicalKey.Space);
        Press(PhysicalKey.Space);
        Assert.True(vm.Settings.ShowMe);
        Assert.Same(link, w.FocusManager.GetFocusedElement());
        Press(PhysicalKey.Enter);
        Assert.Equal("It's on in Rocket League.", Rows(vm)[0].ShowNote);
        Assert.Same(link, w.FocusManager.GetFocusedElement());
        w.Close();
    });

    [Fact]
    public Task Settings_shows_the_way_back_only_when_there_is_one() => Still(() =>
    {
        foreach (var on in new[] { true, false })
        {
            var w = new SettingsWindow { DataContext = new SettingsViewModel(new() { ShowMe = on, ReplayFolderOverride = ScreenshotTests.FakeReplayFolder }) { Section = SettingsSection.RocketLeague }, Width = 600, Height = 720 };
            w.Show();
            Settle(w);
            var toggle = w.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.OffContent as string == "Let Show me open goals in Rocket League");
            Assert.Equal((on, on), (toggle.IsEffectivelyVisible, toggle.IsChecked == true));
            if (on) { toggle.BringIntoView(); Settle(w); ScreenshotTests.Keep(w, "showme-settings"); }
            w.Close();
        }
    });

    sealed class FakeWindow : IGameWindow
    {
        public InFront Front { get; set; } = InFront.App;
        public int Brought;
        public void Bring() => Brought++;
    }

    /// <summary>The replay is open and the game's window is not in front yet: a second click, on this goal or another, a lost connection, a live
    /// match without its guid, or the player going to a third program.</summary>
    [Theory, InlineData("clicks"), InlineData("lost"), InlineData("match"), InlineData("third program")]
    public Task What_happens_while_it_waits_for_the_window(string what) => Ui(async rig =>
    {
        var window = new FakeWindow();
        rig.App.GameWindow = window;
        rig.Click();
        await rig.Say([On("0A1B"), .. Begin("r")]);
        Assert.Equal((1, ShowMeState.Opening), (window.Brought, rig.Row.Show));
        switch (what)
        {
            case "clicks":
                rig.Click();
                rig.Vm.ShowConcededCommand.Execute(rig.Vm.Replays[0].ConcededRows[1]);
                window.Front = InFront.Game;
                break;
            case "lost":
                rig.Game!.Dispose();
                await rig.Until(() => rig.Vm.StatsApi != StatsApiStage.Connected);
                break;
            case "match": await rig.Say(News("MatchDestroyed", "r"), News("MatchCreated", "")); break;
            default: window.Front = InFront.Other; break;
        }
        for (var i = 0; i < 40 && rig.Row.Show == ShowMeState.Opening; i++) { await rig.Pass(ReplayOpener.FrontCheck); await Task.Delay(5); }
        var (state, sent) = what switch
        {
            "clicks" => (ShowMeState.Opened, new[] { LoadIt, SeekIt }),
            "lost" => (ShowMeState.Failed, [LoadIt]),
            "match" => (ShowMeState.Ready, [LoadIt]),
            _ => (ShowMeState.OpenedBehind, [LoadIt, SeekIt]),
        };
        await rig.Until(() => rig.Row.Show == state);
        Assert.Equal(sent, await rig.Sent(sent.Length));
        Assert.Equal(1, window.Brought);
    });
}
