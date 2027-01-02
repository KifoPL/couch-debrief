using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The coach's take on each saved game: asking, the error states, and what John says.</summary>
public class CoachTakeTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 24, 0);
    static readonly Settings WithKey = new() { AiModel = "some/model", AiKeyProtected = "x" };

    static RocketLeagueMetrics Game(bool win = false) => DashboardFixture.Game(Now.AddMinutes(-6), win, dc: 4);

    sealed class Coach
    {
        public int Calls;
        public required Func<int, CancellationToken, Task<string>> Answer;
        public Task<string> Ask(RocketLeagueMetrics _, Action<string> soFar, CancellationToken ct) => Answer(++Calls, ct);
    }

    static MainViewModel Vm(Coach coach, Settings? settings = null, Func<DateTime>? clock = null, Action? openSettings = null,
        Func<TimeSpan, CancellationToken, Task>? wait = null, bool win = false) => new(settings ?? WithKey)
    {
        Clock = clock ?? (() => Now),
        Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(Game(win)),
        AskCoach = coach.Ask,
        OpenSettings = openSettings,
        TakeTimeout = TimeSpan.FromMilliseconds(50),
        Wait = wait ?? ((_, _) => Task.CompletedTask),
    };

    static CoachTakeException Refused(TakeState kind, int seconds = 0) => new(kind, seconds > 0 ? TimeSpan.FromSeconds(seconds) : null);

    [Fact]
    public async Task A_saved_game_goes_pending_then_ready_with_the_take()
    {
        var vm = Vm(new Coach { Answer = (_, _) => Task.FromResult("Four double commits. Sit back.") });
        var seen = new List<TakeState>();
        vm.Replays.CollectionChanged += (_, e) =>
        {
            foreach (ReplayEntry r in e.NewItems!) r.PropertyChanged += (_, p) => { if (p.PropertyName == nameof(ReplayEntry.TakeState)) seen.Add(r.TakeState); };
        };

        await vm.OnReplaySaved("a.replay");

        var entry = Assert.Single(vm.Replays);
        Assert.Equal([TakeState.Pending, TakeState.Ready], seen);
        Assert.Equal("Four double commits. Sit back.", entry.Take);
        Assert.True(entry.HasTake);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent_and_only_the_newest_game_asks_for_one()
    {
        var coach = new Coach { Answer = (_, _) => Task.FromResult("unused") };
        var vm = Vm(coach, new Settings());

        await vm.OnReplaySaved("a.replay");
        await vm.OnReplaySaved("b.replay");

        Assert.Equal(0, coach.Calls);
        Assert.Equal([TakeState.NoKey, TakeState.None], vm.Replays.Select(r => r.TakeState));
        Assert.Equal("Set up the coach in Settings and John has a take on every game.", vm.HeroNote);
        Assert.Equal("Set up the coach", vm.HeroAction);
        Assert.Equal((false, "", vm.HeroNote, vm.HeroAction), (vm.Newest().Ready, vm.Newest().Text, vm.Newest().Note, vm.Newest().Action));
    }

    [Fact]
    public async Task Adding_the_key_in_settings_asks_for_the_newest_games_take()
    {
        var coach = new Coach { Answer = (_, _) => Task.FromResult("Sit back.") };
        var opened = 0;
        var vm = Vm(coach, new Settings(), openSettings: () => opened++);
        await vm.OnReplaySaved("a.replay");

        vm.Press();
        Assert.Equal(1, opened);
        vm.Settings = WithKey;

        Assert.Equal(1, coach.Calls);
        Assert.Equal(TakeState.Ready, vm.Latest!.TakeState);
    }

    [Fact]
    public async Task A_refused_key_shows_bad_key_and_its_action_opens_settings()
    {
        var opened = 0;
        var vm = Vm(new Coach { Answer = (_, _) => throw Refused(TakeState.BadKey) }, openSettings: () => opened++);

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(TakeState.BadKey, vm.Latest!.TakeState);
        Assert.Equal("The AI endpoint turned your key down.", vm.HeroNote);
        Assert.Equal("Check it in Settings", vm.HeroAction);
        vm.Press();
        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task No_answer_in_time_is_a_timeout_and_try_again_asks_again()
    {
        var coach = new Coach
        {
            Answer = async (n, ct) =>
            {
                if (n == 1) await Task.Delay(Timeout.Infinite, ct);
                return "Second time lucky.";
            },
        };
        var vm = Vm(coach);

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(TakeState.Timeout, vm.Latest!.TakeState);
        Assert.Equal("No answer from the AI in 0 seconds.", vm.HeroNote); // the test's 50 ms limit; the app's is 20 s
        Assert.Equal("Try again", vm.HeroAction);
        vm.Press();
        Assert.Equal(2, coach.Calls);
        Assert.Equal("Second time lucky.", vm.Latest.Take);
    }

    [Fact]
    public void The_app_waits_20_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(20), new MainViewModel(WithKey).TakeTimeout);

    [Fact]
    public async Task Any_other_failure_says_it_could_not_reach_the_ai()
    {
        var vm = Vm(new Coach { Answer = (_, _) => throw new HttpRequestException("no network") });

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(TakeState.Failed, vm.Latest!.TakeState);
        Assert.Equal("Couldn't reach the AI.", vm.HeroNote);
        Assert.Equal("Try again", vm.HeroAction);
        Assert.NotEqual("Couldn't read this replay. It may still be saving, or be from an older game version.", vm.Latest.Details);
    }

    [Fact]
    public async Task Rate_limited_counts_down_from_the_servers_wait_then_retries_once()
    {
        var notes = new List<string>();
        MainViewModel vm = null!;
        var coach = new Coach { Answer = (n, _) => n == 1 ? throw Refused(TakeState.RateLimited, 8) : Task.FromResult("Patience pays.") };
        vm = Vm(coach, wait: (d, _) => { Assert.Equal(TimeSpan.FromSeconds(1), d); notes.Add(vm.HeroNote); return Task.CompletedTask; });

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(8, notes.Count);
        Assert.Equal("The AI says too many requests. Trying again in 8 s.", notes[0]);
        Assert.Equal("The AI says too many requests. Trying again in 1 s.", notes[^1]);
        Assert.Equal(2, coach.Calls);
        Assert.Equal("Patience pays.", vm.Latest!.Take);
    }

    [Fact]
    public async Task Rate_limited_without_a_wait_counts_down_from_20_and_retries_only_once()
    {
        var ticks = 0;
        var coach = new Coach { Answer = (_, _) => throw Refused(TakeState.RateLimited) };
        var vm = Vm(coach, wait: (_, _) => { ticks++; return Task.CompletedTask; });

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(20, ticks);
        Assert.Equal(2, coach.Calls);
        Assert.Equal(TakeState.RateLimited, vm.Latest!.TakeState);
        Assert.Equal("The AI says too many requests.", vm.HeroNote); // no more countdown: it waits for "Try now"
        Assert.Equal("Try now", vm.HeroAction);
    }

    [Fact]
    public async Task Try_now_stops_the_countdown()
    {
        MainViewModel vm = null!;
        var coach = new Coach { Answer = (n, _) => n == 1 ? throw Refused(TakeState.RateLimited, 8) : Task.FromResult("Now then.") };
        vm = Vm(coach, wait: (_, _) =>
        {
            if (vm.Latest!.TakeState == TakeState.RateLimited) vm.Press();
            return Task.CompletedTask;
        });

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(2, coach.Calls); // "Try now" asked; the countdown did not ask again after it
        Assert.Equal(TakeState.Ready, vm.Latest!.TakeState);
    }

    [Theory]
    [InlineData(true, "proud", "On your 20:18 win, 3–1.")]
    [InlineData(false, "unimpressed", "On your 20:18 loss, 1–3.")]
    public async Task The_take_holds_johns_bubble_for_45_minutes(bool win, string pose, string note)
    {
        var now = Now;
        var vm = Vm(new Coach { Answer = (_, _) => Task.FromResult("Four double commits. Sit back.") }, clock: () => now, win: win);
        vm.Refresh();
        await vm.OnReplaySaved("a.replay");

        Assert.True(vm.HeroTakes);
        Assert.Equal("Four double commits. Sit back.", vm.Newest().Text);
        Assert.Equal(pose, vm.HeroPose);
        Assert.Equal(note, vm.HeroNote);
        Assert.Equal(JohnState.Roasting, vm.JohnState);
        Assert.Equal(win ? "win" : "loss", vm.JohnReaction);

        now = Now.AddMinutes(44);
        vm.Refresh();
        Assert.Equal("Four double commits. Sit back.", vm.Newest().Text);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        now = Now.AddMinutes(45);
        vm.Refresh();
        Assert.Contains(nameof(MainViewModel.HeroPose), changed);
        Assert.Equal(vm.Coach, Assert.IsType<TalkNow>(vm.Newest()).Text);
        Assert.Equal(vm.Mood.ToString().ToLowerInvariant(), vm.HeroPose);
        Assert.NotEqual(JohnState.Roasting, vm.JohnState);
        Assert.Equal(vm.Status, vm.HeroNote);
        Assert.Equal("Four double commits. Sit back.", vm.Latest!.Take); // still on the session card
    }

    /// <summary>"roast" is each coach's own face at a loss. John's is a grin, and he never laughs at one.</summary>
    [Theory]
    [InlineData(CoachId.John, "unimpressed")]
    [InlineData(CoachId.Marzipan, "roast")]
    [InlineData(CoachId.Jason, "roast")]
    [InlineData(CoachId.Vanessa, "roast")]
    [InlineData(CoachId.Yuki, "roast")]
    [InlineData(CoachId.Tm8, "roast")]
    public async Task The_tray_shows_the_coachs_own_face_at_a_loss(CoachId coach, string pose)
    {
        foreach (var win in new[] { true, false })
        {
            var vm = Vm(new Coach { Answer = (_, _) => Task.FromResult("Sit back.") }, WithKey with { Coach = coach }, win: win);
            await vm.OnReplaySaved("a.replay");
            Assert.Equal(win ? "proud" : pose, vm.HeroPose);
        }
    }

    [Fact]
    public async Task Pending_and_errors_keep_johns_own_line()
    {
        var answer = new TaskCompletionSource<string>();
        var vm = Vm(new Coach { Answer = (_, _) => answer.Task });
        vm.Refresh();
        var saving = vm.OnReplaySaved("a.replay");
        while (vm.Latest!.TakeState != TakeState.Pending) await Task.Delay(5);

        var item = vm.Newest();
        Assert.Equal((false, TalkStage.Dots, false, false), (item.Ready, item.Stage, item.ShowsNote, item.HasAction));
        Assert.Equal(("John is watching the replay…", "John is watching the replay…"), (vm.HeroNote, item.Note));

        answer.SetResult("Done.");
        await saving;
        Assert.Equal((true, TalkStage.None, "Done."), (item.Ready, item.Stage, item.Text));
    }

    [Fact]
    public async Task A_game_the_player_is_not_in_never_asks()
    {
        var coach = new Coach { Answer = (_, _) => Task.FromResult("unused") };
        var vm = new MainViewModel(WithKey) { Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(null), AskCoach = coach.Ask };

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(0, coach.Calls);
        Assert.Equal(TakeState.None, vm.Latest!.TakeState);
        Assert.Equal(vm.Status, vm.HeroNote);
    }

    [Fact]
    public async Task A_new_coach_applies_from_the_next_game_and_leaves_the_current_take()
    {
        MainViewModel vm = null!;
        var coach = new Coach { Answer = (n, _) => Task.FromResult($"Take {n} in {vm.Settings.Coach}.") };
        vm = Vm(coach);
        await vm.OnReplaySaved("a.replay");
        var pose = vm.JohnReaction;

        vm.Settings = vm.Settings with { Coach = CoachId.Tm8 };

        Assert.Equal(1, coach.Calls); // not redone
        Assert.Equal("Take 1 in John.", vm.Newest().Text);
        Assert.Equal(pose, vm.JohnReaction); // his face follows the result, not the pick
        await vm.OnReplaySaved("b.replay");
        Assert.Equal("Take 2 in Tm8.", vm.Newest().Text);
    }

    static readonly Settings WithCopilot = new() { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "t" };

    [Fact]
    public async Task With_copilot_signed_in_no_key_is_needed_and_the_take_is_asked()
    {
        var coach = new Coach { Answer = (_, _) => Task.FromResult("Sit back.") };
        var vm = Vm(coach, WithCopilot);
        Assert.False(vm.NeedsKey);
        Assert.True(new MainViewModel(WithCopilot with { CopilotTokenProtected = null }).NeedsKey);

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(1, coach.Calls);
        Assert.Equal("Sit back.", vm.Latest!.Take);
    }

    [Fact]
    public async Task A_copilot_sign_in_github_turned_down_asks_to_sign_in_again()
    {
        var opened = 0;
        var vm = Vm(new Coach { Answer = (_, _) => throw Refused(TakeState.BadKey) }, WithCopilot, openSettings: () => opened++);

        await vm.OnReplaySaved("a.replay");

        Assert.Equal("GitHub signed you out. Sign in again in Settings.", vm.HeroNote);
        Assert.Equal("Sign in again", vm.HeroAction);
        vm.Press();
        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task A_used_up_copilot_allowance_says_so_and_does_not_retry()
    {
        var coach = new Coach { Answer = (_, _) => throw Refused(TakeState.UsedUp) };
        var vm = Vm(coach, WithCopilot, wait: (_, _) => throw new InvalidOperationException("no countdown"));

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(TakeState.UsedUp, vm.Latest!.TakeState);
        Assert.Equal("Your Copilot allowance is used up until the 1st.", vm.HeroNote);
        Assert.False(vm.Newest().HasAction);
        Assert.Equal(1, coach.Calls);
    }
}
