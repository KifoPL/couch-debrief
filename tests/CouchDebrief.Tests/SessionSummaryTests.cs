using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Each saved game against your usual, and the session summary when Rocket League closes.</summary>
public class SessionSummaryTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    static readonly Settings WithKey = new() { AiModel = "some/model", AiKeyProtected = "x" };

    /// <summary>Tonight, oldest first: a loss, a win, a loss.</summary>
    static readonly RocketLeagueMetrics[] Tonight =
    [
        DashboardFixture.Game(Now.AddMinutes(-23), win: false, dc: 4),
        DashboardFixture.Game(Now.AddMinutes(-14), win: true, dc: 6),
        DashboardFixture.Game(Now.AddMinutes(-6), win: false, dc: 5, missed: 6),
    ];

    sealed class Coach
    {
        public readonly List<SessionVsUsual> Asked = [];
        public Func<SessionVsUsual, CancellationToken, Task<string>> Answer = (_, _) => Task.FromResult("One win, two losses. Set it up first.");
        public Task<string> Ask(SessionVsUsual s, Action<string> soFar, CancellationToken ct) { Asked.Add(s); return Answer(s, ct); }
    }

    static MainViewModel Vm(Coach coach, Settings? settings = null, GameHistory? history = null, IDebriefStore? store = null,
        Action? openSettings = null, Func<DateTime>? clock = null) => new(settings ?? WithKey)
    {
        Clock = clock ?? (() => Now),
        GameStartedAt = DashboardFixture.Started(Now.AddMinutes(-41)),
        History = history ?? DashboardFixture.History(Now.AddDays(-1)),
        Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path)]),
        AskCoach = (_, _, _) => Task.FromResult("Sit back."),
        AskSession = coach.Ask,
        Debriefs = store ?? new InMemoryDebriefStore(),
        OpenSettings = openSettings,
        TakeTimeout = TimeSpan.FromMilliseconds(50),
        GameRunning = true,
    };

    static async Task Save(MainViewModel vm, params int[] which)
    {
        foreach (var i in which) await vm.OnReplaySaved(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_saved_game_is_compared_with_your_usual_game_with_the_same_result()
    {
        var vm = Vm(new Coach());
        await Save(vm, 0, 1);

        var win = vm.Replays[0];
        Assert.True(win.HasVs);
        Assert.True(win.Vs!.Win);
        Assert.Equal(vm.History.Games().Count(g => g.Result == "W") - 1, win.Vs.UsualCount);
        Assert.Equal("↓ Worse", win.VerdictMark);
        Assert.StartsWith("Worse than your usual win: ", win.Verdict);
        Assert.Equal("↑ Better", vm.Replays[1].VerdictMark);
        Assert.True(vm.Replays[1].VerdictBetter);
    }

    [Fact]
    public async Task The_first_win_on_record_says_it_sets_the_bar()
    {
        var losses = GameHistory.InMemory();
        losses.Add(DashboardFixture.Game(Now.AddDays(-2), win: false), Now.AddDays(-2).ToUniversalTime());
        var vm = Vm(new Coach(), history: losses);
        await Save(vm, 1);

        Assert.True(vm.Latest!.Vs!.FirstOfKind);
        Assert.Equal("New bar", vm.Latest.VerdictMark);
        Assert.Equal("Your first win on record. It sets the bar.", vm.Latest.Verdict);
    }

    [Fact]
    public async Task The_per_game_take_is_kept_in_the_debrief_store()
    {
        var store = new InMemoryDebriefStore();
        var vm = Vm(new Coach(), store: store);
        await Save(vm, 2);

        var saved = store.Game(Tonight[2].File)!;
        Assert.Equal(("L", "Sit back."), (saved.Result, saved.Take));
        Assert.Equal(Dashboard.PlayedAt(Tonight[2]), saved.PlayedAt);
    }

    [Fact]
    public async Task Closing_the_game_builds_the_summary_and_asks_the_coach()
    {
        var coach = new Coach();
        var reply = new TaskCompletionSource<string>();
        coach.Answer = (_, _) => reply.Task;
        var store = new InMemoryDebriefStore();
        var vm = Vm(coach, store: store);
        await Save(vm, 0, 1, 2);
        var seen = new List<TakeState>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.SummaryState)) seen.Add(vm.SummaryState); };

        vm.GameRunning = false;

        Assert.True(vm.HasSummary);
        Assert.Equal((1, 2), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Equal(TakeState.Pending, vm.SummaryState);
        Assert.True(vm.Newest() is TalkSummary { Ready: false, Stage: TalkStage.Dots });
        Assert.Equal("John is going over tonight…", vm.HeroNote);
        Assert.Same(vm.Summary, Assert.Single(coach.Asked));

        reply.SetResult("One win, two losses. Set it up first.");
        await Task.Yield();
        Assert.Equal([TakeState.Pending, TakeState.Ready], seen);
        Assert.Equal("One win, two losses. Set it up first.", vm.SummaryTake);
        Assert.Equal(vm.SummaryTake, Assert.IsType<TalkSummary>(vm.Newest()).Text);
        Assert.True(vm.HeroSpeaks);
        Assert.Equal("unimpressed", vm.HeroPose); // more losses than wins
        Assert.Equal("Tonight: 1 W · 2 L in 15 min.", vm.HeroNote); // no play log: the three games' lengths
        Assert.Equal([false, true, false], vm.SummaryDots.Select(d => d.Win));
        Assert.Equal("Missed shots in tonight's losses: 3.5 a game, your usual loss has 2.", vm.SummaryLine);

        var session = Assert.Single(store.Sessions());
        Assert.Equal(Tonight.Select(g => g.File), session.Files);
        Assert.Equal((1, 2, "One win, two losses. Set it up first."), (session.Wins, session.Losses, session.Summary));
    }

    [Fact]
    public async Task Playtime_comes_from_the_play_log_when_it_just_ended()
    {
        var vm = Vm(new Coach());
        vm.PlaySessions = [new(Now.AddMinutes(-41), Now)];
        await Save(vm, 0);
        vm.GameRunning = false;
        Assert.Equal("Tonight: 0 W · 1 L in 41 min.", vm.HeroNote);
        Assert.Equal("Tonight's game", vm.SummaryTitle);
    }

    [Fact]
    public async Task Without_a_key_the_numbers_show_and_nothing_is_sent()
    {
        var coach = new Coach();
        var opened = 0;
        var vm = Vm(coach, new Settings(), openSettings: () => opened++);
        await Save(vm, 0, 1);

        vm.GameRunning = false;

        Assert.Empty(coach.Asked);
        Assert.Equal(TakeState.NoKey, vm.SummaryState);
        Assert.True(vm.HasSummary);
        Assert.Equal("Set up the coach in Settings and John sums up every session.", vm.HeroNote);
        Assert.Equal("Set up the coach", vm.HeroAction);
        Assert.NotEmpty(vm.SummaryLine);

        vm.Press();
        Assert.Equal(1, opened);
        vm.Settings = WithKey; // the key is added in Settings: John sums up the session now
        Assert.Single(coach.Asked);
        Assert.Equal(TakeState.Ready, vm.SummaryState);
    }

    [Theory]
    [InlineData(TakeState.BadKey, "The AI endpoint turned your key down.", "Check it in Settings")]
    [InlineData(TakeState.RateLimited, "The AI says too many requests.", "Try now")]
    [InlineData(TakeState.Failed, "Couldn't reach the AI.", "Try again")]
    public async Task A_refused_summary_shows_why_and_one_action(TakeState kind, string note, string action)
    {
        var coach = new Coach { Answer = (_, _) => Task.FromException<string>(new CoachTakeException(kind, TimeSpan.FromSeconds(20))) };
        var vm = Vm(coach);
        await Save(vm, 0);

        vm.GameRunning = false;

        Assert.Equal(kind, vm.SummaryState);
        Assert.Equal(note, vm.HeroNote);
        Assert.Equal(action, vm.HeroAction);
        Assert.Equal((false, note, action), (vm.Newest().Ready, vm.Newest().Note, vm.Newest().Action));
    }

    [Fact]
    public async Task No_answer_in_time_is_a_timeout_and_try_again_asks_again()
    {
        var coach = new Coach { Answer = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; } };
        var vm = Vm(coach);
        await Save(vm, 0);

        vm.GameRunning = false;
        await WaitFor(() => vm.SummaryState == TakeState.Timeout);
        Assert.Equal("No answer from the AI in 0 seconds.", vm.HeroNote);

        coach.Answer = (_, _) => Task.FromResult("One loss. Shoot less.");
        vm.Press();
        Assert.Equal(TakeState.Ready, vm.SummaryState);
        Assert.Equal(2, coach.Asked.Count);
    }

    [Fact]
    public async Task Starting_the_game_again_clears_the_summary_and_the_next_saved_game_starts_a_new_list()
    {
        var coach = new Coach();
        var clock = Now.AddMinutes(-12); // after its second game and before its third
        var vm = Vm(coach, clock: () => clock);
        await Save(vm, 0, 1);
        vm.GameRunning = false;
        Assert.True(vm.HasSummary);

        vm.GameRunning = true;

        Assert.False(vm.HasSummary);
        Assert.Null(vm.Summary);
        Assert.False(vm.HeroSession);
        Assert.Equal((2, "Last session"), (vm.Replays.Count, vm.SessionHeader));

        clock = Now;
        await Save(vm, 2);
        Assert.Equal("This session", vm.SessionHeader);
        vm.GameRunning = false;
        Assert.Equal((0, 1), (vm.Summary!.Wins, vm.Summary.Losses)); // only the game saved since the restart
        Assert.Single(vm.Replays);
    }

    /// <summary>The last session's games stay on the list after the game starts, but John, the summary and the saved sessions leave them alone.</summary>
    [Fact]
    public async Task The_last_sessions_games_count_for_nothing_in_the_new_one()
    {
        var coach = new Coach();
        var store = new InMemoryDebriefStore();
        var clock = Now.AddMinutes(-12); // after its second game and before its third
        var vm = Vm(coach, store: store, clock: () => clock);
        await Save(vm, 0, 1);
        vm.Replays[1].ConcededOpen = true;
        var cards = vm.Replays.ToList();
        vm.GameRunning = false;
        var saved = Assert.Single(store.Sessions());

        foreach (var running in (bool[])[true, false, true]) // started, closed with nothing saved, started once more
        {
            clock = clock.AddMinutes(1);
            vm.GameRunning = running;
            vm.Refresh();
            vm.ShowRecounted();
            Assert.Equal(cards, vm.Replays); // the same cards, so what was open stays open
            Assert.Equal("Last session", vm.SessionHeader);
            Assert.True(vm.Replays[1].ConcededOpen);
            Assert.Null(vm.Latest);
            Assert.Null(vm.Summary);
            Assert.Empty(vm.SummaryDots);
            if (running) Assert.IsType<TalkNow>(vm.Newest());
            else Assert.True(vm.Newest() is TalkNow or TalkSummary, $"{vm.Newest()}"); // never a game of that session
            Assert.False(vm.HeroShare is not null || vm.HeroTakes);
            Assert.DoesNotContain(vm.Talk.OfType<TalkTake>(), t => t.ShowsVerdict || t.LinksBelow);
            Assert.Equal(running ? "John is watching. Save a replay and he'll have notes." : "John is on the couch until Rocket League starts.", vm.HeroNote);
            Assert.Equal(running ? JohnState.Watching : JohnState.Idle, vm.JohnState);
            Assert.Equal(saved, Assert.Single(store.Sessions()));
            Assert.Single(coach.Asked);
        }

        clock = Now;
        await Save(vm, 2);
        Assert.StartsWith("1 replay this session", vm.Status);
        vm.GameRunning = false;
        Assert.Equal(1, vm.Summary!.Games);
        Assert.Equal([Tonight[2].File], store.Sessions()[^1].Files);
    }

    [Fact]
    public void Closing_the_game_with_nothing_saved_brings_no_summary()
    {
        var coach = new Coach();
        var vm = Vm(coach);
        vm.GameRunning = false;
        Assert.Null(vm.Summary);
        Assert.False(vm.HeroSession);
        Assert.Empty(coach.Asked);
    }

    [Fact]
    public async Task An_answer_for_a_session_that_already_ended_is_dropped()
    {
        var reply = new TaskCompletionSource<string>();
        var coach = new Coach { Answer = (_, _) => reply.Task };
        var vm = Vm(coach);
        await Save(vm, 0);
        vm.GameRunning = false;
        vm.GameRunning = true; // started again before John answered

        reply.SetResult("Too late.");
        await Task.Yield();

        Assert.Equal("", vm.SummaryTake);
        Assert.Equal(TakeState.None, vm.SummaryState);
    }

    /// <summary>Tonight's games, where game 2's analysis only finishes when the test says so.</summary>
    static (MainViewModel Vm, TaskCompletionSource<RocketLeagueMetrics?> Late) WithLateGame(Coach coach, IDebriefStore? store = null)
    {
        var late = new TaskCompletionSource<RocketLeagueMetrics?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new MainViewModel(WithKey)
        {
            Clock = () => Now, GameStartedAt = DashboardFixture.Started(Now.AddMinutes(-41)), History = DashboardFixture.History(Now.AddDays(-1)),
            Analyze = (path, _) => path == "2" ? late.Task : Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path)]),
            AskCoach = (_, _, _) => Task.FromResult("Sit back."), AskSession = coach.Ask, Debriefs = store ?? new InMemoryDebriefStore(),
            GameRunning = true,
        };
        return (vm, late);
    }

    /// <summary>Regression: a replay still being read when the game closed was left out of the summary and its record.</summary>
    [Fact]
    public async Task A_game_still_being_read_when_the_game_closes_joins_the_summary_and_john_is_asked_once()
    {
        var coach = new Coach();
        var store = new InMemoryDebriefStore();
        var (vm, late) = WithLateGame(coach, store);
        await Save(vm, 0, 1);
        var reading = vm.OnReplaySaved("2");

        vm.GameRunning = false;

        Assert.Equal((1, 1), (vm.Summary!.Wins, vm.Summary.Losses)); // the numbers so far show at once
        Assert.Equal(TakeState.Pending, vm.SummaryState);
        Assert.Empty(coach.Asked); // John waits for the last game

        late.SetResult(Tonight[2]);
        await reading;

        Assert.Equal((1, 2), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Same(vm.Summary, Assert.Single(coach.Asked));
        Assert.Equal(TakeState.Ready, vm.SummaryState);
        Assert.Equal(Tonight.Select(g => g.File), Assert.Single(store.Sessions()).Files);
    }

    [Fact]
    public async Task A_session_whose_only_game_is_still_being_read_gets_its_summary_when_it_is_in()
    {
        var coach = new Coach();
        var (vm, late) = WithLateGame(coach);
        var reading = vm.OnReplaySaved("2");

        vm.GameRunning = false;
        Assert.Null(vm.Summary);

        late.SetResult(Tonight[2]);
        await reading;

        Assert.Equal((0, 1), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Single(coach.Asked);
    }

    [Fact]
    public async Task A_late_game_that_cannot_be_read_still_lets_john_sum_up_the_rest()
    {
        var coach = new Coach();
        var (vm, late) = WithLateGame(coach);
        await Save(vm, 0, 1);
        var reading = vm.OnReplaySaved("2");
        vm.GameRunning = false;
        Assert.Empty(coach.Asked);

        late.SetException(new InvalidDataException("corrupt"));
        await reading;

        Assert.Equal((1, 1), (vm.Summary!.Wins, vm.Summary.Losses));
        Assert.Same(vm.Summary, Assert.Single(coach.Asked));
        Assert.Equal(TakeState.Ready, vm.SummaryState);
    }

    [Fact]
    public async Task A_game_read_after_the_next_session_started_does_not_bring_back_the_old_summary()
    {
        var coach = new Coach();
        var (vm, late) = WithLateGame(coach);
        var reading = vm.OnReplaySaved("2");
        vm.GameRunning = false;
        vm.GameRunning = true;

        late.SetResult(Tonight[2]);
        await reading;

        Assert.Null(vm.Summary);
        Assert.Empty(coach.Asked);
    }

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
