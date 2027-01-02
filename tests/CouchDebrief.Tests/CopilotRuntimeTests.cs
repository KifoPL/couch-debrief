using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The Copilot download as the player meets it: Settings, the dashboard line, and takes that wait for it. The download itself
/// is finished by hand here; <see cref="CopilotInstallerTests"/> has the real one.</summary>
public class CopilotRuntimeTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    static readonly Settings SignedIn = new() { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "saved-token" };

    /// <summary>One app: the runtime, the dashboard and its settings file. Every step finishes when the test says so.</summary>
    internal sealed class World
    {
        public readonly CopilotRuntime Runtime;
        public readonly MainViewModel Main;
        public readonly List<string> Asked = [];
        public Settings? Written; // what is on disk
        public int Fetches, Restores;
        public bool InUse, OnDisk = true, Restorable = true;
        public CancellationToken Cancelled;
        public Func<Task<string>>? Answer; // a take or summary that ends when the test says so
        TaskCompletionSource _fetch = new();
        Action<RuntimeStage, int> _report = (_, _) => { };

        public World(Settings settings, bool ready = false, bool playing = true, bool duringGame = true, GameHistory? history = null)
        {
            Runtime = new CopilotRuntime
            {
                Stage = ready ? RuntimeStage.Ready : RuntimeStage.Missing, Declined = settings.CopilotDownloadDeclined,
                Fetch = (report, ct) => { Fetches++; _report = report; Cancelled = ct; _fetch = new(); var f = _fetch; ct.Register(() => f.TrySetCanceled()); return f.Task; },
                Delete = () => !InUse, Restore = () => { Restores++; return Restorable; }, IsOnDisk = () => OnDisk,
            };
            var saved = 0;
            Main = new MainViewModel(settings)
            {
                Runtime = Runtime, DownloadsDuringGame = duringGame, SaveSettings = () => Written = Main!.Settings, Clock = () => Now, GameStartedAt = DashboardFixture.Started(Now.AddMinutes(-41)), GameRunning = playing,
                History = history ?? GameHistory.InMemory(), PlaySessions = [new(Now.AddMinutes(-41), Now)],
                Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(Now.AddMinutes(-6 + saved++), win: false, dc: 4)),
                AskCoach = (g, _, _) => { Asked.Add(g.File); return Answer?.Invoke() ?? Task.FromResult("Four double commits, two while already behind. Down a goal, let your teammate go first and sit back."); },
                AskSession = (_, _, _) => { Asked.Add("session"); return Answer?.Invoke() ?? Task.FromResult("Sat back late."); },
            };
            Main.Refresh();
        }

        public void At(RuntimeStage stage, int percent = 100) => _report(stage, percent);
        public void Done() => _fetch.TrySetResult();
        public void Fail(RuntimeProblem p) => _fetch.SetException(new RuntimeDownloadException(p));
        public void Break(Exception e) => _fetch.SetException(e);
        public Task Save(string file = "a.replay") => Main.OnReplaySaved(file);
    }

    static World Make(Settings settings, bool ready = false, bool playing = true, bool duringGame = true)
    {
        SynchronizationContext.SetSynchronizationContext(null); // the fakes' answers continue on the spot, as in CopilotSigninTests
        return new World(settings, ready, playing, duringGame);
    }

    static SettingsViewModel Settings(World w) => new(w.Main.Settings, () => w.Main.Settings) { Runtime = w.Runtime };

    [Fact]
    public void Sizes_come_from_the_pinned_bytes() =>
        Assert.Equal(("112 MB", "287 MB", "470 MB"), (CopilotRuntime.Size, CopilotRuntime.InstalledSize, CopilotRuntime.SpaceNeeded));

    [Fact]
    public void Download_comes_first_and_sign_in_takes_its_place()
    {
        var w = Make(new Settings());
        var vm = Settings(w);
        vm.IsCopilotProvider = true;
        Assert.Equal((true, true, false, "Download · 112 MB"), (vm.ShowGate, vm.ShowRuntimeStart, vm.ShowSignInButton, w.Runtime.DownloadLabel));
        vm.SaveCommand.Execute(null);
        Assert.Equal("Download Copilot and sign in first, or pick another provider.", vm.Error);

        w.Runtime.StartCommand.Execute(null);
        Assert.Null(vm.Error);
        w.At(RuntimeStage.Downloading, 42);
        Assert.Equal(("Downloading… 42%", true, true, false), (w.Runtime.Line, w.Runtime.CanCancel, vm.ShowRuntimeBusy, vm.ShowRuntimeStart));
        vm.SaveCommand.Execute(null);
        Assert.Equal("Wait for the download, then sign in with GitHub.", vm.Error);
        w.At(RuntimeStage.Verifying);
        Assert.Equal(("Verifying…", true), (w.Runtime.Line, w.Runtime.CanCancel));
        w.At(RuntimeStage.Installing);
        Assert.Equal(("Installing…", false), (w.Runtime.Line, w.Runtime.CanCancel));
        w.Runtime.CancelCommand.Execute(null); // too late: it finishes
        Assert.Equal(RuntimeStage.Installing, w.Runtime.Stage);
        w.Done();
        Assert.Equal((true, true, false, false), (vm.ShowSignInButton, vm.ShowInstalled, vm.ShowGate, vm.ShowRuntimeBusy));
        Assert.Equal("Sign in with GitHub", vm.SignInLabel);
    }

    [Fact]
    public void Cancel_goes_back_to_the_start_stops_the_download_and_late_reports_change_nothing()
    {
        var w = Make(new Settings());
        w.Runtime.StartCommand.Execute(null);
        w.At(RuntimeStage.Downloading, 42);
        w.Runtime.CancelCommand.Execute(null);
        w.At(RuntimeStage.Installing);
        Assert.Equal((RuntimeStage.Missing, true, true), (w.Runtime.Stage, w.Cancelled.IsCancellationRequested, w.Runtime.Declined));

        w.Runtime.StartCommand.Execute(null); // Download again
        Assert.Equal((2, 0, false), (w.Fetches, w.Runtime.Percent, w.Runtime.Declined));
        w.Done();
        w.At(RuntimeStage.Downloading, 99);
        Assert.True(w.Runtime.IsReady);
    }

    [Theory]
    [InlineData(RuntimeProblem.Offline, "Download failed: couldn't reach GitHub. Check your connection.", "Copilot didn't download: couldn't reach GitHub.")]
    [InlineData(RuntimeProblem.Stalled, "Download failed: nothing arrived for 30 seconds.", "Copilot didn't download: nothing arrived for 30 seconds.")]
    [InlineData(RuntimeProblem.DiskFull, "Copilot needs 470 MB free on C: to install.", "Copilot needs 470 MB free on C: to install.")]
    [InlineData(RuntimeProblem.Mismatch, "Download failed: the file didn't pass its check, so it was deleted.", "Copilot didn't download: the file didn't pass its check.")]
    [InlineData(RuntimeProblem.Vanished, "Something deleted Copilot's files right after they were installed. Check your antivirus.", "Something deleted Copilot's files right after they were installed. Check your antivirus.")]
    [InlineData(RuntimeProblem.Other, "Download failed. Nothing was installed.", "Copilot didn't download.")]
    public void Each_failure_has_its_line_and_try_again(RuntimeProblem problem, string settings, string dashboard)
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        if (problem == RuntimeProblem.Other) w.Break(new InvalidOperationException()); else w.Fail(problem);
        Assert.Equal((settings, "Try again", false), (w.Runtime.Error, w.Runtime.DownloadLabel, w.Runtime.Declined));
        Assert.Equal((dashboard, "Try again"), (w.Main.HeroNote, w.Main.HeroAction));
        var vm = Settings(w);
        Assert.Equal((true, "Copilot is a separate download now. You stay signed in."), (vm.IsSignedIn && vm.ShowRuntimeStart, vm.SignedInLine));
        w.Main.Press();
        Assert.Equal((2, RuntimeStage.Downloading), (w.Fetches, w.Runtime.Stage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_signed_in_player_gets_it_by_itself_also_during_a_game_unless_that_is_turned_off(bool duringGame)
    {
        var w = Make(SignedIn, playing: true, duringGame: duringGame);
        w.Main.FetchRuntimeIfNeeded();
        Assert.Equal(duringGame ? 1 : 0, w.Fetches);
        w.Main.GameRunning = false;
        Assert.Equal(1, w.Fetches); // it waited for the game to close
        w.Done();
        Assert.Equal(SignedIn, w.Main.Settings); // token, login and choice as they were
        Assert.Null(w.Written);
    }

    [Fact]
    public void Nobody_else_gets_a_download_by_itself()
    {
        foreach (var s in new[] { new Settings(), SignedIn with { UseCopilot = false }, SignedIn with { CopilotTokenProtected = null }, SignedIn with { CopilotDownloadDeclined = true } })
        {
            var w = Make(s);
            w.Main.FetchRuntimeIfNeeded();
            Assert.Equal(0, w.Fetches);
        }
        var ready = Make(SignedIn, ready: true);
        ready.Main.FetchRuntimeIfNeeded();
        Assert.Equal(0, ready.Fetches);
    }

    [Fact]
    public async Task Takes_wait_for_the_download_and_only_the_newest_is_asked()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        w.At(RuntimeStage.Downloading, 42);
        Assert.Equal("Downloading Copilot… 42%", w.Main.HeroNote);
        await w.Save("a.replay");
        await w.Save("b.replay");
        Assert.Equal([TakeState.NoRuntime, TakeState.None], w.Main.Replays.Select(r => r.TakeState));
        Assert.Equal(("Downloading Copilot… 42%. John's take comes right after.", true, 42, TalkStage.None, JohnState.Notes),
            (w.Main.HeroNote, w.Main.Newest().Downloads, w.Main.Newest().Percent, w.Main.Newest().Stage, w.Main.JohnState));
        w.At(RuntimeStage.Installing);
        Assert.Equal("Installing Copilot… John's take comes right after.", w.Main.HeroNote);
        Assert.Empty(w.Asked);
        w.Done();
        Assert.Single(w.Asked);
        Assert.Equal((TakeState.Ready, true), (w.Main.Latest!.TakeState, w.Main.HeroTakes));
        Assert.Equal(1, w.Fetches);
    }

    [Fact]
    public async Task The_session_summary_waits_too()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        await w.Save();
        w.Main.GameRunning = false;
        Assert.Equal(TakeState.NoRuntime, w.Main.SummaryState);
        Assert.Contains("John's summary comes right after.", w.Main.HeroNote);
        w.Done();
        Assert.Equal((TakeState.Ready, "Sat back late."), (w.Main.SummaryState, w.Main.Newest().Text));
    }

    [Fact]
    public async Task Offline_keeps_the_player_on_copilot_with_stats_and_tries_again_at_the_next_game()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        w.Fail(RuntimeProblem.Offline);
        await w.Save("a.replay");
        Assert.Equal((2, true, TakeState.NoRuntime), (w.Fetches, w.Main.HasGames, w.Main.Latest!.TakeState));
        w.Fail(RuntimeProblem.Offline);
        Assert.Equal(("Copilot didn't download: couldn't reach GitHub.", TakeState.NoRuntime), (w.Main.HeroNote, w.Main.Latest.TakeState));
        Assert.Equal(SignedIn, w.Main.Settings);
        await w.Save("b.replay");
        Assert.Equal(3, w.Fetches);
        w.Done();
        Assert.Equal(TakeState.Ready, w.Main.Latest!.TakeState);
    }

    [Fact]
    public async Task Cancel_and_remove_are_saved_and_hold_after_a_restart_until_download_is_pressed()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        w.Runtime.CancelCommand.Execute(null);
        Assert.Equal(SignedIn with { CopilotDownloadDeclined = true }, w.Written);
        Assert.Equal(("Copilot isn't downloaded, so John has no takes.", "Download · 112 MB"), (w.Main.HeroNote, w.Main.HeroAction));

        var again = Make(w.Written!); // the restart
        again.Main.FetchRuntimeIfNeeded();
        await again.Save();
        Assert.Equal((0, TakeState.NoRuntime), (again.Fetches, again.Main.Latest!.TakeState));
        again.Main.Press();
        Assert.Equal((1, SignedIn), (again.Fetches, again.Written));
        again.Done();
        Assert.Single(again.Asked);

        var vm = Settings(again);
        vm.AskRemoveCommand.Execute(null);
        Assert.Equal((true, "Remove 287 MB", false), (vm.ShowSignedInConfirm, vm.RemoveLabel, vm.ShowLinks));
        vm.KeepRuntimeCommand.Execute(null);
        Assert.True(again.Runtime.IsReady && vm.ShowLinks);
        vm.AskRemoveCommand.Execute(null);
        vm.RemoveRuntimeCommand.Execute(null);
        Assert.Equal((true, "Download · 112 MB", "Copilot isn't downloaded, so there are no takes."), (again.Written!.CopilotDownloadDeclined, again.Runtime.DownloadLabel, vm.SignedInLine));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // something deleted the files meanwhile: then it downloads
    public void Removed_while_in_use_comes_back_without_a_download(bool restorable)
    {
        var w = Make(SignedIn, ready: true);
        w.InUse = true;
        w.Restorable = restorable;
        w.Runtime.Remove();
        Assert.Equal(("Copilot is removed, so John has no takes.", "Use Copilot again"), (w.Main.HeroNote, w.Main.HeroAction));
        w.Main.Press();
        Assert.Equal((1, restorable ? 0 : 1, restorable), (w.Restores, w.Fetches, w.Runtime.IsReady));
        Assert.False(w.Runtime.Declined);
    }

    [Fact]
    public async Task Files_deleted_behind_the_apps_back_are_fetched_again_instead_of_a_failed_take()
    {
        var w = Make(SignedIn, ready: true);
        w.OnDisk = false;
        await w.Save();
        Assert.Equal((TakeState.NoRuntime, 1), (w.Main.Latest!.TakeState, w.Fetches));
        Assert.Empty(w.Asked);
    }

    [Fact]
    public async Task Download_pressed_under_a_refused_take_starts_once_and_cancel_stops_it()
    {
        var w = Make(SignedIn with { CopilotDownloadDeclined = true });
        await w.Save();
        w.Main.SetTake(w.Main.Latest!, TakeState.BadKey);
        w.Main.Press();
        Assert.Equal((1, RuntimeStage.Downloading, false), (w.Fetches, w.Runtime.Stage, w.Runtime.Declined));
        w.Runtime.CancelCommand.Execute(null);
        Assert.Equal((1, RuntimeStage.Missing, true), (w.Fetches, w.Runtime.Stage, w.Cancelled.IsCancellationRequested));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // removed in use, and the files are gone after all
    public void Start_called_again_by_whoever_hears_it_starts_one_download(bool removedInUse)
    {
        var w = Make(SignedIn, ready: removedInUse);
        w.InUse = true;
        w.Restorable = false;
        if (removedInUse) w.Runtime.Remove(); else w.Runtime.Declined = true;
        w.Runtime.PropertyChanged += (_, _) => _ = w.Runtime.Start();
        w.Runtime.StartCommand.Execute(null);
        Assert.Equal((1, RuntimeStage.Downloading), (w.Fetches, w.Runtime.Stage));
    }

    [Theory]
    [InlineData(TakeState.BadKey)]
    [InlineData(TakeState.NoKey)]
    public async Task Only_a_new_ai_setup_asks_a_refused_take_again(TakeState refused)
    {
        var w = Make(SignedIn, ready: true);
        await w.Save();
        w.Main.GameRunning = false; // the summary, asked too
        Assert.Equal(2, w.Asked.Count);
        w.Main.SetTake(w.Main.Latest!, refused);
        w.Main.SetSummary(refused);
        w.Main.Settings = w.Main.Settings with { CoachFirstName = "Kim", StartWithWindows = false };
        w.Runtime.Remove(); // saves the player's answer
        Assert.Equal((2, refused, refused), (w.Asked.Count, w.Main.Latest!.TakeState, w.Main.SummaryState));

        w.Runtime.Stage = RuntimeStage.Ready;
        w.Main.Settings = w.Main.Settings with { CopilotTokenProtected = "new-token" };
        Assert.Equal((4, TakeState.Ready, TakeState.Ready), (w.Asked.Count, w.Main.Latest.TakeState, w.Main.SummaryState));
    }

    public static TheoryData<Settings> Setups => new()
    {
        SignedIn with { UseCopilot = false }, SignedIn with { UseCopilot = false, AiKeyProtected = "k2" }, SignedIn with { UseCopilot = false, AiModel = "m2" },
        SignedIn with { UseCopilot = false, AiBaseUrl = "https://example.test/v1" }, SignedIn with { UseChatGpt = true, ChatGptTokenProtected = "c", ChatGptPlanUsage = true },
    };

    [Theory]
    [MemberData(nameof(Setups))]
    public async Task Provider_key_model_and_endpoint_each_count_as_a_new_setup(Settings to)
    {
        var key = new Settings { AiKeyProtected = "k", AiModel = "m" };
        var from = to is { UseChatGpt: true } or { AiKeyProtected: null, AiModel: "", AiBaseUrl: "https://openrouter.ai/api/v1" } ? SignedIn with { AiKeyProtected = "k", AiModel = "m" } : key;
        to = to with { AiKeyProtected = to.AiKeyProtected ?? "k", AiModel = to.AiModel is "" ? "m" : to.AiModel };
        var w = Make(from, ready: true);
        await w.Save();
        w.Main.SetTake(w.Main.Latest!, TakeState.BadKey);
        w.Main.Settings = to;
        Assert.Equal((2, TakeState.Ready), (w.Asked.Count, w.Main.Latest!.TakeState));
    }

    [Fact]
    public async Task Files_deleted_after_every_install_end_in_a_failure_after_one_retry()
    {
        var w = Make(SignedIn);
        w.OnDisk = false;
        await w.Save("a.replay");
        for (var i = 0; i < 5; i++) w.Done();
        Assert.Equal((2, RuntimeStage.Failed, RuntimeProblem.Vanished, TakeState.NoRuntime), (w.Fetches, w.Runtime.Stage, w.Runtime.Problem, w.Main.Latest!.TakeState));
        Assert.Equal((w.Runtime.Error, "Try again"), (w.Main.HeroNote, w.Main.HeroAction));
        await w.Save("b.replay"); // not 112 MB a game either
        Assert.Equal(2, w.Fetches);

        w.OnDisk = true; // the antivirus was told
        w.Main.Press();
        w.Done();
        Assert.Equal((3, TakeState.Ready), (w.Fetches, w.Main.Latest!.TakeState));
        w.OnDisk = false; // much later: again one retry
        await w.Save("c.replay");
        Assert.Equal((4, RuntimeStage.Downloading), (w.Fetches, w.Runtime.Stage));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removed_while_a_take_is_on_its_way_it_waits_for_the_next_download(bool summary)
    {
        var w = Make(SignedIn, ready: true);
        if (summary) await w.Save();
        var answer = new TaskCompletionSource<string>();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        w.Answer = () => { asked.TrySetResult(); return answer.Task; };
        var asking = summary ? Task.CompletedTask : w.Save();
        if (summary) w.Main.GameRunning = false;
        await asked.Task; // reading a game ends on the pool
        TakeState State() => summary ? w.Main.SummaryState : w.Main.Latest!.TakeState;
        Assert.Equal(TakeState.Pending, State());
        w.Runtime.Remove();
        answer.SetException(new CoachTakeException(TakeState.NoRuntime));
        await asking;
        Assert.Equal((TakeState.NoRuntime, 0), (State(), w.Fetches));
        w.Answer = null;
        w.Main.Press();
        w.Done();
        Assert.Equal((TakeState.Ready, 1), (State(), w.Fetches));
    }

    [Fact]
    public async Task A_runtime_that_is_here_but_cannot_be_found_is_asked_twice_not_for_ever()
    {
        var w = Make(SignedIn, ready: true);
        w.Answer = () => throw new CoachTakeException(TakeState.NoRuntime);
        await w.Save();
        Assert.Equal((2, TakeState.Failed), (w.Asked.Count, w.Main.Latest!.TakeState));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Switching_back_to_copilot_downloads_unless_it_was_declined(bool declined, int fetches)
    {
        var w = Make(SignedIn with { UseCopilot = false, AiModel = "m", AiKeyProtected = "k", CopilotDownloadDeclined = declined });
        w.Main.FetchRuntimeIfNeeded();
        Assert.Equal(0, w.Fetches);
        var vm = Settings(w);
        vm.Saved += s => w.Main.Settings = s;
        vm.IsCopilotProvider = true;
        vm.SaveCommand.Execute(null);
        Assert.True(w.Main.Settings.UseCopilot);
        Assert.Equal((fetches, declined), (w.Fetches, w.Runtime.Declined));
    }

    [Fact]
    public async Task Removed_during_the_plan_check_shows_the_download_not_a_github_refusal()
    {
        var w = Make(new Settings(), ready: true);
        var vm = Settings(w);
        vm.RequestCode = _ => Task.FromResult(new DeviceCode("WDJB-MJHT", "https://github.com/login/device", TimeSpan.FromMinutes(15)));
        vm.AwaitApproval = (_, _) => Task.FromResult(new CopilotToken("t", null, null));
        vm.CheckPlan = (_, _) => { w.OnDisk = false; throw new CoachTakeException(TakeState.NoRuntime); };
        await vm.SignInCommand.ExecuteAsync(null);
        Assert.Equal((CopilotState.SignedOut, true, "Download · 112 MB"), (vm.State, vm.ShowGate, w.Runtime.DownloadLabel));
    }

    [Fact]
    public void Sign_in_without_the_files_goes_back_to_the_download()
    {
        var w = Make(new Settings(), ready: true);
        var vm = Settings(w);
        vm.IsCopilotProvider = true;
        w.OnDisk = false;
        vm.SignInCommand.Execute(null);
        Assert.Equal((CopilotState.SignedOut, true, "Download · 112 MB"), (vm.State, vm.ShowGate, w.Runtime.DownloadLabel));
    }

    [Fact]
    public async Task Another_provider_picked_during_the_download_takes_over()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        await w.Save();
        w.Main.Settings = SignedIn with { UseCopilot = false, AiModel = "m", AiKeyProtected = "x" };
        Assert.Single(w.Asked);
        Assert.Equal(TakeState.Ready, w.Main.Latest!.TakeState);
    }

    [Fact]
    public void A_percent_redraws_the_line_and_the_bar_and_nothing_else()
    {
        var w = Make(SignedIn);
        w.Main.FetchRuntimeIfNeeded();
        w.At(RuntimeStage.Downloading, 1);
        var vm = Settings(w);
        List<string?> main = [], settings = [], bubble = [];
        var item = w.Main.Newest();
        w.Main.PropertyChanged += (_, e) => main.Add(e.PropertyName);
        item.PropertyChanged += (_, e) => bubble.Add(e.PropertyName);
        vm.PropertyChanged += (_, e) => settings.Add(e.PropertyName);
        w.At(RuntimeStage.Downloading, 2);
        Assert.Equal([nameof(MainViewModel.HeroNote)], main); // the tray
        Assert.Equal([nameof(TalkItem.Note), nameof(TalkItem.Percent), nameof(TalkItem.ShowsNote)], bubble.Order());
        Assert.Equal(("Downloading Copilot… 2%", 2), (item.Note, item.Percent));
        Assert.Empty(settings);
    }

    [Fact]
    public void Closing_settings_lets_go_of_the_runtime_and_the_download_goes_on()
    {
        var w = Make(new Settings());
        var vm = Settings(w);
        vm.IsCopilotProvider = true;
        w.Runtime.StartCommand.Execute(null);
        vm.Closed();
        var heard = 0;
        vm.PropertyChanged += (_, _) => heard++;
        w.At(RuntimeStage.Installing);
        w.Done();
        Assert.Equal((0, true), (heard, w.Runtime.IsReady));
    }

    [Fact]
    public void Saving_settings_keeps_what_the_player_said_about_the_download()
    {
        var w = Make(SignedIn);
        var vm = Settings(w);
        w.Main.FetchRuntimeIfNeeded();
        w.Runtime.CancelCommand.Execute(null); // pressed in this very window
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal((true, true, "saved-token"), (saved!.CopilotDownloadDeclined, saved.UseCopilot, saved.CopilotTokenProtected));
    }
}
