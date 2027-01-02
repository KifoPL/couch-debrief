using System.ComponentModel;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>A line that was written before the coach got another name follows the new one.</summary>
public class RenameTests
{
    static readonly DateTime Now = AskFixture.Now;

    static MainViewModel Vm(Settings settings, Func<Task<string>>? reply = null)
    {
        Task<string> Say() => reply?.Invoke() ?? Task.FromResult("ok");
        var vm = new MainViewModel(settings)
        {
            History = GameHistory.InMemory(), HistoryRead = true, Clock = () => Now, GameStartedAt = () => Now.AddMinutes(-20), GameRunning = true,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(AskFixture.Game(Now.AddMinutes(-int.Parse(path)), true, "3-1")),
            AskCoach = (_, _, _) => Say(), AskSession = (_, _, _) => Say(), AskQuestion = (_, _, _, _) => Say(),
        };
        vm.Refresh();
        return vm;
    }

    /// <summary>Every line on the cards, in the conversation and in the tray.</summary>
    static List<string> Lines(MainViewModel vm) =>
        [.. vm.Replays.Select(r => r.TakeNote), vm.SummaryNote, vm.HeroNote, .. vm.Turns.Select(t => t.Note), .. vm.Talk.SelectMany(t => new[] { t.Note, t.Text }), vm.Status, vm.EmptyHint, vm.KeyHint, vm.AskSetupLine, vm.ReminderTitle, vm.ReminderText, vm.GoalPendingLine];

    static void Follows(MainViewModel vm, params string[] says)
    {
        Assert.All(says, s => Assert.Contains(string.Format(s, "John"), Lines(vm)));
        vm.Settings = vm.Settings with { CoachFirstName = "Jan" };
        Assert.All(says, s => Assert.Contains(string.Format(s, "Jan"), Lines(vm)));
        Assert.DoesNotContain(Lines(vm), l => l.Contains("John"));
        vm.Settings = vm.Settings with { CoachFirstName = "", Coach = CoachId.Vanessa }; // the picked coach's own name
        Assert.All(says, s => Assert.Contains(string.Format(s, "Vanessa"), Lines(vm)));
        Assert.DoesNotContain(Lines(vm), l => l.Contains("Jan "));
    }

    [Theory, InlineData(false, "Set up the coach in Settings and {0}"), InlineData(true, "Turn on plan usage in Settings and {0}")]
    public async Task The_way_to_set_up_an_ai_follows_the_name(bool plan, string start)
    {
        var vm = Vm(plan ? new Settings { UseChatGpt = true, ChatGptTokenProtected = "x" } : new Settings());
        await vm.OnReplaySaved("6");
        Follows(vm, start + " has a take on every game.");
        vm.Settings = vm.Settings with { Coach = CoachId.John };
        vm.GameRunning = false;
        Follows(vm, start + " sums up every session.");
    }

    [Fact]
    public async Task The_lines_of_what_he_is_busy_with_follow_the_name()
    {
        var vm = Vm(AskFixture.WithKey, () => new TaskCompletionSource<string>().Task);
        var saving = vm.OnReplaySaved("6");
        for (var i = 0; i < 500 && vm.Latest?.TakeState != TakeState.Pending; i++) await Task.Delay(5);
        vm.Question = "Why?";
        vm.SendQuestionCommand.Execute(null);
        Follows(vm, "{0} is watching the replay…", "{0} is going over your games…");
        vm.Settings = vm.Settings with { Coach = CoachId.John };
        vm.GameRunning = false;
        Follows(vm, "{0} is going over tonight…");
        Assert.False(saving.IsCompleted);
    }

    [Fact]
    public async Task A_question_without_copilots_files_follows_the_name()
    {
        var runtime = new CopilotRuntime { Fetch = (_, _) => new TaskCompletionSource().Task };
        var vm = AskFixture.Vm(settings: new Settings { UseCopilot = true, CopilotTokenProtected = "x" }, runtime: runtime);
        vm.AskQuestion = (_, _, _, _) => { runtime.Declined = true; runtime.Stage = RuntimeStage.Missing; throw new CoachTakeException(TakeState.NoRuntime); };
        vm.Question = "q";
        vm.SendQuestionCommand.Execute(null);
        await Task.Yield();
        Follows(vm, "Copilot isn't downloaded, so {0} has no takes.");
        Assert.Contains("Vanessa", vm.Turn!.Note);
    }

    [Fact]
    public void The_reminder_line_in_settings_is_told_about_a_typed_name_and_a_picked_coach()
    {
        var vm = new SettingsViewModel(new Settings());
        List<string?> told = [];
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.CoachFirstName = "Jan";
        Assert.Contains(nameof(vm.ReminderStatus), told);
        Assert.Contains("Jan says so", vm.ReminderStatus);
        told.Clear();
        vm.CoachFirstName = "";
        told.Clear();
        vm.Coach = CoachId.Vanessa;
        Assert.Contains(nameof(vm.ReminderStatus), told);
    }
}

/// <summary>His words show, also when the file they are kept in does not take them.</summary>
public sealed class FailedSaveTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("cd-failed-save").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    sealed class Broken : IDebriefStore
    {
        public void Save(GameDebrief game) => throw new InvalidOperationException("no");
        public void Save(SessionDebrief session) => throw new InvalidOperationException("no");
        public void Save(QuestionDebrief question) => throw new InvalidOperationException("no");
        public GameDebrief? Game(string file) => null;
        public IReadOnlyList<GameDebrief> Games() => [];
        public IReadOnlyList<QuestionDebrief> Questions() => [];
        public IReadOnlyList<SessionDebrief> Sessions() => [];
        public void SetPlayer(string playerId) { }
    }

    [Fact]
    public void A_store_that_throws_stops_no_take_no_summary_and_no_answer()
    {
        List<string> log = [];
        var vm = AskFixture.Vm(words: new Broken(), log: log.Add);
        vm.Question = AskFixture.OnMe;
        vm.SendQuestionCommand.Execute(null);
        Assert.Equal(3, vm.Talk.OfType<TalkTake>().Count(t => t.Ready));
        Assert.True(Assert.Single(vm.Talk.OfType<TalkSummary>()).Ready);
        Assert.Equal(AskFixture.Answer(AskFixture.OnMe), Assert.Single(vm.Talk.OfType<TalkAnswer>()).Text);
        Assert.Equal(["take not saved, InvalidOperationException"], log); // six saves failed, all in one streak
    }

    /// <summary>A replay came in while Rocket League never ran, then another player was picked: there is no session to sum up. It was tried, with no end time to save.</summary>
    [Fact]
    public async Task Another_player_without_a_session_saves_none()
    {
        List<string> log = [];
        var sums = 0;
        var vm = new MainViewModel(AskFixture.WithKey)
        {
            History = GameHistory.InMemory(), HistoryRead = true, Clock = () => AskFixture.Now, Log = log.Add, AskCoach = (_, _, _) => Task.FromResult("ok"),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(AskFixture.Game(AskFixture.Now.AddMinutes(-6), true, "3-1")), AskSession = (_, _, _) => { sums++; return Task.FromResult("sum"); },
        };
        await vm.OnReplaySaved("a");
        await vm.OnPlayerChanged();
        for (var i = 0; i < 500 && vm.Latest?.TakeState != TakeState.Ready; i++) await Task.Delay(5);
        Assert.Equal((TakeState.Ready, 0), (vm.Latest!.TakeState, sums));
        Assert.Empty(log);
        Assert.Empty(vm.Debriefs.Sessions());
    }

    [Fact]
    public void A_streak_of_failures_is_one_line_and_a_save_that_worked_ends_it()
    {
        List<string> log = [];
        var failures = new SaveFailures();
        foreach (var e in new Exception?[] { null, new IOException("C:\\Users\\Kestrel"), new UnauthorizedAccessException(), null, null, new IOException() }) failures.Note(log.Add, "take", e);
        Assert.Equal(["take not saved, IOException", "take not saved, IOException"], log);
    }

    /// <summary>The files catch a full disk or a held file themselves, so they say it themselves.</summary>
    [Theory, InlineData("history"), InlineData("take"), InlineData("goal"), InlineData("playtime")]
    public void A_file_that_cannot_be_written_says_so_once_for_each_streak(string what)
    {
        var path = Path.Combine(_dir, "Kestrel.json");
        List<string> log = [];
        var games = GameHistory.Load(null, path);
        var words = FileDebriefStore.Load(null, path);
        var goal = GoalStore.Load(null, path);
        var played = PlayLog.Load(path);
        (games.Log, words.Log, goal.Log, played.Log) = (log.Add, log.Add, log.Add, log.Add);
        void Save()
        {
            switch (what)
            {
                case "history": games.Save(); break;
                case "take": words.Save(new GameDebrief("a.replay", AskFixture.Now, "W", "Kestrel, call it.")); break;
                case "goal": goal.Save(null); break;
                default: played.Begin(AskFixture.Now); played.Stop(AskFixture.Now); break; // two saves, one streak
            }
        }

        Save();
        Assert.Empty(log);
        void Block() { File.Delete(path); Directory.CreateDirectory(Path.Combine(path, "in the way")); }
        Block();
        Save(); Save();
        if (what == "take") words.Save(new QuestionDebrief(AskFixture.Now, "q", "a")); // the same file
        var line = Assert.Single(log);
        Assert.Matches($"^{what} not saved, (IOException|UnauthorizedAccessException)$", line);

        Directory.Delete(path, recursive: true);
        Save();
        Assert.True(File.Exists(path));
        Assert.Single(log);
        Block();
        Save();
        Assert.Equal([line, line], log);
    }

    /// <summary>A folder is in the file's place, so every write fails; the take came after its game left the list.</summary>
    [Fact]
    public async Task A_late_take_shows_when_the_file_cannot_be_written()
    {
        var path = Path.Combine(_dir, "debriefs.json");
        Directory.CreateDirectory(Path.Combine(path, "in the way"));
        var (now, late) = (AskFixture.Now, new TaskCompletionSource<string>());
        var asked = 0;
        var vm = new MainViewModel(AskFixture.WithKey)
        {
            History = GameHistory.InMemory(), HistoryRead = true, Clock = () => now, Debriefs = FileDebriefStore.Load(null, path), GameStartedAt = DashboardFixture.Started(now.AddMinutes(-20), now.AddMinutes(10)), GameRunning = true,
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(AskFixture.Game(now.AddMinutes(-6), true, "3-1")),
            AskCoach = (_, _, _) => ++asked == 1 ? late.Task : new TaskCompletionSource<string>().Task,
        };
        vm.Refresh();
        _ = vm.OnReplaySaved("a");
        for (var i = 0; i < 500 && asked < 1; i++) await Task.Delay(5);
        vm.GameRunning = false;
        now = now.AddMinutes(20);
        vm.GameRunning = true;
        _ = vm.OnReplaySaved("b");
        for (var i = 0; i < 500 && asked < 2; i++) await Task.Delay(5);
        Assert.Single(vm.Replays);
        vm.OpenPiles(); // its session is over
        late.SetResult("Late, but here.");
        for (var i = 0; i < 500 && !vm.Talk.Any(t => t.Text == "Late, but here."); i++) await Task.Delay(5);
        Assert.Contains(vm.Talk, t => t is TalkTake { Ready: true, Text: "Late, but here." });
        Assert.False(File.Exists(path));
    }
}
