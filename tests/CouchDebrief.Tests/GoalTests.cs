using System.Net;
using System.Net.Http;
using System.Text.Json;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.GoalFixture;

namespace CouchDebrief.Tests;

/// <summary>The 15-game goal (#100): rules, goals.json, the prompt and the view model.</summary>
public class GoalTests
{
    const string LocalImproved = "That doesn't look like luck, and I did check. Pick the next thing before it creeps back.";

    static string TempPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cd-goals", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "goals.json");
    }

    static GoalResult Verdict(string stat, Story story)
    {
        var o = Goals.Options(Before().Games(), null).Single(x => x.Stat.Key == stat);
        var goal = new Goal(stat, 2, Start, o.Baseline);
        return Goals.Judge(o.Stat, o.Baseline, Goals.Played(goal, [.. GoalGames(15, story)], _ => true));
    }

    // ---- The offer ----

    [Fact]
    public void Ten_counting_games_bring_the_offer_and_nine_do_not()
    {
        var nine = Before(9);
        // Neither of these counts: too short, and a teammate gone.
        Add(nine, Game(Start.AddHours(-3), true, 2, length: 149), Game(Start.AddHours(-2), false, 9, mateShare: 0.5));
        var vm = Vm(nine, () => Start);
        Assert.Equal(GoalStage.Hidden, vm.GoalStage);
        Assert.True(vm.ShowNextGame); // the dashboard as it was

        vm = Vm(Before(10), () => Start);
        Assert.Equal(GoalStage.Offer, vm.GoalStage);
        Assert.False(vm.ShowNextGame);
        Assert.True(vm.GoalKeepsFix); // the same sentence, inside the offer
        Assert.Equal([Dc, Boost, Accuracy], vm.GoalChoices.Select(c => c.Key).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("double_commits", Dc)]
    [InlineData("dc_behind", Dc)]
    [InlineData("missed_shots", Accuracy)]
    [InlineData("pct_zero_boost", Boost)]
    public void The_fix_this_next_stat_is_offered_first(string fix, string first) =>
        Assert.Equal(first, Goals.Options(Before().Games(), fix)[0].Stat.Key);

    [Fact]
    public void Pick_another_changes_the_question_and_not_now_leaves_only_the_link()
    {
        var vm = Vm(Before(), () => Start);
        Assert.Equal("Fewer double commits over your next 15 saved games?", vm.GoalAsk);
        Assert.Equal("John's pick", Assert.Single(vm.GoalChoices, c => c.Suggested).Tag);
        vm.ChooseGoalCommand.Execute(null);
        vm.PickGoalCommand.Execute(Accuracy);
        Assert.Equal("Better shot accuracy over your next 15 saved games?", vm.GoalAsk);
        Assert.Equal(Accuracy, Assert.Single(vm.GoalChoices, c => c.Picked).Key);

        vm.DeclineGoalCommand.Execute(null);
        Assert.Equal((GoalStage.Declined, false, false), (vm.GoalStage, vm.GoalOffered, vm.GoalChoosing));
        vm.Refresh();
        Assert.True(vm.GoalDeclined);
        vm.OfferGoalCommand.Execute(null);
        Assert.True(vm.GoalOffered);
    }

    [Fact]
    public void The_minute_refresh_keeps_the_rows_so_the_keyboard_focus_stays()
    {
        var offer = Vm(Before(), () => Start);
        offer.PickGoalCommand.Execute(Boost);
        var rows = offer.GoalChoices;
        offer.Refresh();
        Assert.Same(rows, offer.GoalChoices);

        var running = Running(played: 3);
        var steps = running.GoalSteps;
        running.Refresh();
        Assert.Same(steps, running.GoalSteps);
    }

    [Fact]
    public void One_v_one_never_offers_double_commits()
    {
        var vm = Vm(Before(teamSize: 1), () => Start);
        Assert.Equal(1, vm.Mode);
        Assert.Equal([Boost, Accuracy], vm.GoalChoices.Select(c => c.Key).Order(StringComparer.Ordinal));
    }

    // ---- Which games count ----

    [Fact]
    public void Only_counting_games_after_the_start_move_the_bar()
    {
        var history = Before();
        var vm = Running(history: history);
        Assert.Equal("0 of 15 games", vm.GoalCount);
        var day = Start.AddDays(1);
        Add(history,
            Game(day, true, 1, teamSize: 3), Game(day.AddHours(1), true, 1, length: 149), Game(day.AddHours(2), false, 1, mateShare: 0.5),
            Game(Start.AddHours(-1), true, 1));
        history.Add(Game(day.AddHours(3), true, 1) with { Date = "" }, DateTime.UtcNow);
        vm.Refresh();
        Assert.Equal("0 of 15 games", vm.GoalCount);

        var counts = Game(day.AddHours(4), true, 1, length: 150);
        Add(history, counts);
        vm.Refresh();
        Assert.Equal("1 of 15 games", vm.GoalCount);
        history.Add(counts with { File = "again.replay" }, DateTime.UtcNow);
        vm.Refresh();
        Assert.Equal("1 of 15 games", vm.GoalCount);
    }

    /// <summary>The scan reads the newest file first, so the copy that counts can turn up after the other one was counted.</summary>
    [Fact]
    public void An_earlier_copy_read_later_replaces_the_one_counted()
    {
        var history = Before();
        var vm = Running(history: history);
        var g = Game(Start.AddDays(1), true, 1);
        history.Add(g with { File = "second.replay" }, DateTime.UtcNow);
        vm.Refresh();
        Assert.Equal("1 of 15 games", vm.GoalCount);
        history.Add(g with { File = "first.replay" }, DateTime.UtcNow.AddHours(-1));
        vm.Refresh();
        Assert.Equal("1 of 15 games", vm.GoalCount);
        Assert.Equal("first.replay", Assert.Single(vm.SavedGoal.Goal!.Games).File);
    }

    [Fact]
    public void Counted_games_stay_when_the_history_is_rebuilt_and_a_renamed_copy_adds_nothing()
    {
        var store = GoalStore.InMemory();
        var before = Running(played: 6, store: store).GoalSoFar;
        var empty = GameHistory.InMemory();
        var vm = Vm(empty, () => Now, store);
        Assert.Equal(("6 of 15 games", before), (vm.GoalCount, vm.GoalSoFar));
        Add(empty, GoalGame(Story.Improved, 2) with { File = "renamed.replay" });
        vm.Refresh();
        Assert.Equal("6 of 15 games", vm.GoalCount);
        Add(empty, GoalGame(Story.Improved, 6));
        vm.Refresh();
        Assert.Equal("7 of 15 games", vm.GoalCount);
    }

    /// <summary>Games played while the app was closed are read newest first: the first 15 played decide, not the first 15 read.</summary>
    [Fact]
    public void The_verdict_waits_for_the_scan_and_takes_the_first_fifteen_played()
    {
        var history = Before();
        var vm = Running(played: 10, history: history);
        (vm.HistoryRead, vm.Scan) = (false, (0, 8));
        // Three games too many, played after the 15th and read first.
        Add(history, Enumerable.Range(1, 3).Select(i => Game(Now.AddMinutes(10 * i), true, 9)));
        Add(history, GoalGames(15).Skip(12));
        vm.Refresh();
        Assert.Equal(GoalStage.Running, vm.GoalStage);
        Add(history, GoalGames(15));
        vm.Refresh();
        Assert.Equal(GoalStage.Running, vm.GoalStage);
        vm.EndScan(completed: true);
        Assert.Equal(GoalStage.Verdict, vm.GoalStage);
        Assert.Equal(GoalGames(15).Select(g => g.File), vm.SavedGoal.Goal!.Games.Select(g => g.File));
    }

    // ---- The numbers and the verdict ----

    [Fact]
    public void It_is_too_early_to_compare_until_the_fifth_game()
    {
        Assert.Equal("4.9 a game before. Too early to compare.", Running(played: 4).GoalSoFar);
        Assert.Equal("3.4 a game so far, 4.9 before.", Running(played: 5).GoalSoFar);
        Assert.Contains("% so far, ", Running(Accuracy, 5, Story.Accuracy).GoalSoFar);
    }

    [Fact]
    public void The_baseline_is_the_last_thirty_counting_games_and_never_moves()
    {
        var history = Before();
        var vm = Running(history: history);
        var frozen = vm.SavedGoal.Goal!.Baseline;
        Assert.Equal(history.Games().TakeLast(30).Select(g => g.File), frozen.Select(g => g.File));
        Add(history, Game(Start.AddHours(-1), false, 40)); // an older game imported later
        Add(history, GoalGames(7));
        vm.Refresh();
        Assert.Same(frozen, vm.SavedGoal.Goal!.Baseline);
        Assert.EndsWith("4.9 before.", vm.GoalSoFar);
    }

    [Theory]
    [InlineData(Dc, 0, GoalResult.Improved)]
    [InlineData(Dc, 1, GoalResult.NoChange)]
    [InlineData(Dc, 2, GoalResult.NoChange)]
    [InlineData(Dc, 3, GoalResult.Worse)]
    [InlineData(Accuracy, 4, GoalResult.Improved)]
    public void The_rule_decides_the_verdict_the_same_way_every_time(string stat, int story, GoalResult want)
    {
        Assert.Equal(want, Verdict(stat, (Story)story));
        Assert.Equal(want, Verdict(stat, (Story)story));
    }

    static IReadOnlyList<GoalGame> Flat(int n, double of, double per = 1) =>
        [.. Enumerable.Range(0, n).Select(i => new GoalGame($"{of}-{i}", Start.AddHours(i), i % 2 == 0 ? "W" : "L", of, per))];

    /// <summary>Every game the same, so luck never explains the gap: only the size of the change is left to judge.</summary>
    [Theory]
    [InlineData(Dc, 10, 8.6, GoalResult.NoChange)] // 14%
    [InlineData(Dc, 10, 8.4, GoalResult.Improved)]
    [InlineData(Dc, 10, 12, GoalResult.Worse)]
    [InlineData(Dc, 1, 0.6, GoalResult.NoChange)] // 40%, but not half a double commit
    [InlineData(Boost, 6, 4.5, GoalResult.NoChange)] // 25%, but under 2 points
    [InlineData(Boost, 12, 9, GoalResult.Improved)]
    public void A_change_must_be_big_enough_to_feel(string stat, double before, double after, GoalResult want) =>
        Assert.Equal(want, Goals.Judge(Goals.Stat(stat), Flat(30, before), Flat(15, after)));

    [Fact]
    public void Winning_more_is_not_progress()
    {
        // Two double commits in every win, eight in every loss, before and after; only the win rate changes.
        static IReadOnlyList<GoalGame> Games(int wins, int losses, string p) =>
            [.. Enumerable.Range(0, wins + losses).Select(i => new GoalGame($"{p}{i}", Start, i < wins ? "W" : "L", i < wins ? 2 : 8, 1))];
        Assert.Equal(GoalResult.NoChange, Goals.Judge(Goals.Stat(Dc), Games(15, 15, "b"), Games(12, 3, "a")));
    }

    [Fact]
    public void Shot_accuracy_is_pooled_and_no_shots_is_no_change()
    {
        var s = Goals.Stat(Accuracy);
        Assert.Equal(40, Goals.Value(s, [new("a", Start, "W", 1, 1), new("b", Start, "L", 3, 9)]));
        Assert.Null(Goals.Value(s, Flat(3, 0, 0)));
        Assert.Equal(GoalResult.NoChange, Goals.Judge(s, Flat(30, 1, 2), Flat(15, 0, 0)));
    }

    // ---- The words ----

    [Fact]
    public async Task The_verdict_shows_at_once_and_the_words_follow_once()
    {
        var answer = new TaskCompletionSource<string>();
        var asked = new List<Goal>();
        var history = Before();
        var vm = Running(played: 14, history: history, ask: (g, _) => { asked.Add(g); return answer.Task; });
        Assert.Empty(asked);
        Add(history, GoalGames(15));
        vm.Refresh();
        Assert.Equal(("↑ Improved", "Double commits: 4.9 a game before, 2.8 now.", true, false), (vm.GoalMark, vm.GoalNumbers, vm.GoalPending, vm.GoalWorded));
        vm.Refresh();
        Assert.Equal(GoalResult.Improved, Assert.Single(asked).Result);

        answer.SetResult("Told you.");
        await Until(() => vm.GoalWorded);
        Assert.Equal("Told you.", vm.GoalVerdict);
        vm.Refresh();
        Assert.Single(asked);
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Theory]
    [InlineData("nokey")]
    [InlineData("error")]
    [InlineData("empty")]
    [InlineData("silence")]
    public async Task Without_an_answer_the_local_line_stands_in(string how)
    {
        var asked = 0;
        var vm = Running(played: 15, key: how != "nokey", timeout: TimeSpan.FromMilliseconds(how == "silence" ? 50 : 20_000), ask: (_, _) =>
        {
            asked++;
            return how switch
            {
                "error" => Task.FromException<string>(new CoachTakeException(TakeState.RateLimited)),
                "empty" => Task.FromResult(" "),
                _ => new TaskCompletionSource<string>().Task, // also deaf to the cancellation
            };
        });
        Assert.Equal("↑ Improved", vm.GoalMark);
        await Until(() => vm.GoalWorded);
        Assert.Equal(LocalImproved, vm.GoalVerdict);
        vm.Refresh();
        Assert.Equal(how == "nokey" ? 0 : 1, asked);
    }

    [Fact]
    public void The_default_timeout_is_twenty_seconds() => Assert.Equal(TimeSpan.FromSeconds(20), new MainViewModel(new Settings()).TakeTimeout);

    [Fact]
    public async Task Words_for_a_goal_that_is_gone_are_dropped()
    {
        var answer = new TaskCompletionSource<string>();
        var vm = Running(played: 15, ask: (_, _) => answer.Task);
        vm.ClearGoalCommand.Execute(null);
        vm.StartGoalCommand.Execute(null);
        answer.SetResult("Late.");
        await Task.Delay(50);
        Assert.Equal((GoalStage.Running, ""), (vm.GoalStage, vm.GoalVerdict));
        Assert.Null(vm.SavedGoal.Goal!.Verdict);
    }

    [Theory]
    [InlineData(0, "improved")]
    [InlineData(2, "no change")]
    [InlineData(3, "worse")]
    public void The_prompt_holds_the_decided_verdict_and_its_numbers(int story, string verdict)
    {
        var vm = Running(played: 15, story: (Story)story);
        var goal = vm.SavedGoal.Goal!;
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            var (system, user) = CoachPrompt.BuildGoal(goal, "Agnes", coach, PlayerPronouns.NotSet);
            using var json = JsonDocument.Parse(user);
            string? S(string k) => json.RootElement.GetProperty(k).GetString();
            Assert.Equal((Dc, "4.9", verdict), (S("stat"), S("before"), S("verdict")));
            Assert.Equal(15, json.RootElement.GetProperty("games").GetInt32());
            Assert.Contains($"{S("after")} now.", vm.GoalNumbers);
            Assert.StartsWith($"You are Agnes Debrief ({Coaches.Of(coach).Pronouns.Label})", system);
            Assert.Contains("verdict is already decided", system);
            Assert.Contains("no other number", system);
            Assert.Contains($"The verdict is {verdict}:", system);
            Assert.EndsWith(CoachPrompt.Manner(coach, verdict == "improved" ? CoachPrompt.Moment.Plain : CoachPrompt.Moment.Fix), system);
        }
    }

    sealed class Endpoint(string content) : HttpMessageHandler
    {
        public string Body = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })) };
        }
    }

    [Fact]
    public async Task The_words_come_through_the_coach_path_cleaned_and_an_empty_reply_fails()
    {
        var goal = Running(played: 15).SavedGoal.Goal!;
        var settings = new Settings { AiBaseUrl = "https://ai.test/v1", AiModel = "some/model", AiKeyProtected = "x", Coach = CoachId.Tm8 };
        var endpoint = new Endpoint("  \"2.8 a game.\n Keep calling it.\" ");
        using var http = new HttpClient(endpoint);
        Assert.Equal("2.8 a game. Keep calling it.", await CoachClient.AskGoalAsync(http, settings, "sk-test", goal, default));
        Assert.Contains("everyone gets in solo queue", endpoint.Body);
        Assert.DoesNotContain("\"stream\"", endpoint.Body); // it comes whole

        using var silent = new HttpClient(new Endpoint(" \"\" "));
        Assert.Equal(TakeState.Failed, (await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskGoalAsync(silent, settings, "sk-test", goal, default))).Kind);

        // A plan is asked with the same prompt.
        var prompt = CoachPrompt.BuildGoal(goal, "Tm8", CoachId.Tm8);
        Assert.Equal("From the plan.", await CoachClient.AskGoalAsync(http, settings with { UseCopilot = true }, null, goal, default,
            copilot: (system, user, _, _) => { Assert.Equal(prompt, (system, user)); return Task.FromResult("From the plan."); }));
    }

    // ---- Ending, the next one, and the rest of the dashboard ----

    [Fact]
    public void Ending_asks_first_and_gives_no_verdict()
    {
        var vm = Running(played: 9);
        vm.AskEndGoalCommand.Execute(null);
        Assert.Equal((true, false, "End this goal at 9 of 15? There's no verdict then."), (vm.GoalEnds, vm.GoalRuns, vm.GoalEndAsk));
        vm.KeepGoalCommand.Execute(null);
        Assert.Equal((false, true, "9 of 15 games"), (vm.GoalEnds, vm.GoalRuns, vm.GoalCount));
        vm.AskEndGoalCommand.Execute(null);
        vm.ClearGoalCommand.Execute(null);
        Assert.Equal((GoalStage.Offer, "", false), (vm.GoalStage, vm.GoalMark, vm.GoalEnding));
        Assert.Null(vm.SavedGoal.Goal);
    }

    [Fact]
    public void The_verdict_stays_until_next_goal_brings_a_new_offer()
    {
        var history = Before();
        var vm = Running(played: 15, history: history);
        var (mark, numbers) = (vm.GoalMark, vm.GoalNumbers);
        Add(history, Enumerable.Range(1, 4).Select(i => Game(Now.AddMinutes(10 * i), false, 20)));
        vm.Refresh();
        Assert.Equal((GoalStage.Verdict, mark, numbers), (vm.GoalStage, vm.GoalMark, vm.GoalNumbers));
        vm.ClearGoalCommand.Execute(null);
        Assert.Equal(GoalStage.Offer, vm.GoalStage);
        Assert.Contains(vm.GoalChoices, c => c.Key == Dc); // the same stat can come up again
    }

    [Fact]
    public void While_a_goal_runs_everything_points_at_its_stat()
    {
        var history = Before();
        var vm = Running(Accuracy, 0, history: history);
        Assert.Contains("your goal starts with the next one", vm.Coach);
        Add(history, GoalGame(Story.Improved, 13)); // a loss, so no streak of wins takes his line
        vm.Refresh();
        Assert.Contains("you're 1 game into your goal", vm.Coach);
        Assert.False(vm.ShowNextGame);
        Assert.Equal("missed_shots", vm.Focus!.Key);
        Assert.Equal("Missed shots", Assert.Single(vm.Comparisons, c => c.Worst).Label);
        Assert.Equal("Pick a corner before you shoot.", vm.GoalAdvice);

        // On another mode's dashboard, takes and the table keep the goal's stat.
        for (var i = 0; i < 8; i++) Add(history, Game(Start.AddDays(-3).AddMinutes(20 * i), i % 2 == 0, i % 2 == 0 ? 1 : 6, teamSize: 3));
        vm.Refresh();
        vm.PickModeCommand.Execute(3);
        Assert.Equal("missed_shots", vm.FocusFor(GoalGame(Story.Improved, 0))!.Key);
        Assert.Equal("missed_shots", vm.Focus!.Key);
        Assert.Equal("Missed shots", Assert.Single(vm.Comparisons, c => c.Worst).Label); // one fix at a time, in every mode
        Assert.False(vm.ShowNextGame);
        Assert.Equal("Goal: better shot accuracy · 2v2", vm.GoalTitle);
        Assert.DoesNotContain("one stat sets", vm.Coach);
    }

    [Fact]
    public void Without_a_goal_the_coach_line_is_as_before() =>
        Assert.EndsWith("one stat sets your losses apart from your wins. It's on the dashboard.", Vm(Before(), () => Start).Coach);

    // ---- goals.json ----

    [Fact]
    public void A_running_goal_and_a_worded_verdict_survive_a_restart()
    {
        var path = TempPath();
        var history = Before();
        var vm = Running(played: 9, history: history, store: GoalStore.Load("epic:k", path));
        var again = Vm(history, () => Now, GoalStore.Load("epic:k", path));
        Assert.Equal((GoalStage.Running, vm.GoalTitle, vm.GoalCount, vm.GoalSoFar), (again.GoalStage, again.GoalTitle, again.GoalCount, again.GoalSoFar));
        var (was, now) = (vm.SavedGoal.Goal!, again.SavedGoal.Goal!);
        Assert.Equal((was.Stat, was.Mode, was.Start), (now.Stat, now.Mode, now.Start));
        Assert.Equal(was.Baseline, now.Baseline);
        Assert.Equal(was.Games, now.Games);

        Add(history, GoalGames(15));
        again.Refresh();
        Assert.True(again.GoalWorded);
        var asked = 0;
        var third = Vm(history, () => Now, GoalStore.Load("epic:k", path), ask: (_, _) => { asked++; return Task.FromResult("Something else."); });
        Assert.Equal((again.GoalMark, again.GoalNumbers, again.GoalVerdict, 0), (third.GoalMark, third.GoalNumbers, third.GoalVerdict, asked));
    }

    [Fact]
    public void Not_now_is_not_kept_after_a_restart()
    {
        var path = TempPath();
        Vm(Before(), () => Start, GoalStore.Load("epic:k", path)).DeclineGoalCommand.Execute(null);
        Assert.Equal(GoalStage.Offer, Vm(Before(), () => Start, GoalStore.Load("epic:k", path)).GoalStage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_verdict_left_without_words_gets_them_on_the_next_start(bool key)
    {
        var path = TempPath();
        var history = Before();
        Assert.True(Running(played: 15, history: history, store: GoalStore.Load("epic:k", path), ask: (_, _) => new TaskCompletionSource<string>().Task).GoalPending);
        var asked = 0;
        var vm = Vm(history, () => Now, GoalStore.Load("epic:k", path), key, (_, _) => { asked++; return Task.FromResult("Better late."); });
        Assert.True(vm.GoalWorded);
        Assert.Equal(key ? "Better late." : LocalImproved, vm.GoalVerdict);
        vm.Refresh();
        Assert.Equal(key ? 1 : 0, asked);
    }

    /// <summary>The verdict never reads the baseline from the history: a rebuilt one would turn it into "No change".</summary>
    [Fact]
    public void The_file_holds_all_the_verdict_needs_when_the_history_is_gone()
    {
        var path = TempPath();
        Running(played: 14, store: GoalStore.Load("epic:k", path));
        using (var json = JsonDocument.Parse(File.ReadAllText(path)))
        {
            var goal = json.RootElement.GetProperty("Goal");
            Assert.Equal((30, 14), (goal.GetProperty("Baseline").GetArrayLength(), goal.GetProperty("Games").GetArrayLength()));
            foreach (var g in goal.GetProperty("Baseline").EnumerateArray().Concat(goal.GetProperty("Games").EnumerateArray()))
                Assert.True(g.GetProperty("File").GetString()!.Length > 0 && g.GetProperty("Result").GetString() is "W" or "L"
                            && g.GetProperty("Of").GetDouble() >= 0 && g.GetProperty("Per").GetDouble() == 1);
        }
        var history = GameHistory.InMemory();
        Add(history, GoalGame(Story.Improved, 14));
        var vm = Vm(history, () => Now, GoalStore.Load("epic:k", path));
        Assert.Equal(("↑ Improved", "Double commits: 4.9 a game before, 2.8 now."), (vm.GoalMark, vm.GoalNumbers));
    }

    [Theory]
    [InlineData("{ \"Version\": 1, \"Goal\": {\"Stat\": ")]
    [InlineData("null")]
    [InlineData("{ \"Version\": 2 }")]
    [InlineData("""{ "Version": 1, "Goal": { "Stat": "goals", "Mode": 2, "Start": "2026-12-11T18:00:00", "Baseline": [] } }""")]
    [InlineData("""{ "Version": 1, "Goal": { "Stat": "double_commits", "Mode": 2, "Start": "2026-12-11T18:00:00", "Baseline": null, "Games": [null] } }""")]
    [InlineData("""{ "Version": 1, "Goal": { "Stat": "double_commits", "Result": "Great" } }""")]
    public void A_damaged_file_is_kept_aside_and_a_goal_can_start(string damaged)
    {
        var path = TempPath();
        File.WriteAllText(path, damaged);
        var vm = Vm(Before(), () => Start, GoalStore.Load("epic:k", path));
        Assert.Equal(damaged, File.ReadAllText(path + ".bad"));
        Assert.Equal(GoalStage.Offer, vm.GoalStage);
        vm.StartGoalCommand.Execute(null);
        Assert.Equal(Dc, GoalStore.Load("epic:k", path).Goal!.Stat);
    }

    [Fact]
    public void A_missing_file_is_no_goal_and_loading_writes_nothing()
    {
        var path = TempPath();
        Assert.Null(GoalStore.Load("epic:k", path).Goal);
        Assert.False(File.Exists(path));
        Assert.Equal("goals.json", Path.GetFileName(GoalStore.DefaultPath));
        Assert.Equal(Path.GetDirectoryName(GameHistory.DefaultPath), Path.GetDirectoryName(GoalStore.DefaultPath));
    }

    [Fact]
    public async Task Another_player_clears_the_goal_and_finding_the_first_one_keeps_it()
    {
        var path = TempPath();
        var vm = Running(played: 3, store: GoalStore.Load(null, path));
        vm.SavedGoal.SetPlayer("epic:k"); // the player was just worked out
        Assert.Equal(GoalStage.Running, vm.GoalStage);
        Assert.NotNull(GoalStore.Load("epic:k", path).Goal);
        Assert.Null(GoalStore.Load("epic:other", path).Goal);

        vm.SavedGoal.SetPlayer("epic:other");
        await vm.OnPlayerChanged();
        Assert.Equal(GoalStage.Offer, vm.GoalStage);
        Assert.Null(GoalStore.Load("epic:other", path).Goal);
    }

    /// <summary>A goal writes only its own file: history.json and debriefs.json stay byte for byte as they were.</summary>
    [Fact]
    public void A_goal_leaves_the_other_files_alone()
    {
        var path = TempPath();
        string Next(string name) => Path.Combine(Path.GetDirectoryName(path)!, name);
        var history = GameHistory.Load("epic:k", Next("history.json"));
        Add(history, Before().Games());
        Add(history, GoalGames(15));
        history.Save();
        FileDebriefStore.Load("epic:k", Next("debriefs.json")).Save(new GameDebrief("a.replay", Now, "W", "Clean win."));
        var before = (File.ReadAllText(Next("history.json")), File.ReadAllText(Next("debriefs.json")));

        var clock = Start;
        var vm = Vm(GameHistory.Load("epic:k", Next("history.json")), () => clock, GoalStore.Load("epic:k", path));
        vm.StartGoalCommand.Execute(null);
        clock = Now;
        vm.Refresh();
        vm.History.Save();
        Assert.Equal(GoalStage.Verdict, vm.GoalStage);
        Assert.Equal(before, (File.ReadAllText(Next("history.json")), File.ReadAllText(Next("debriefs.json"))));
        Assert.DoesNotContain(typeof(Settings).GetProperties(), p => p.Name.Contains("Goal", StringComparison.Ordinal));
    }

    // ---- Edge cases ----

    /// <summary>The offer is about "Fix this next" and moves with it, until the player picks a stat himself.</summary>
    [Fact]
    public void The_offer_follows_fix_this_next_until_the_player_picks()
    {
        static MainViewModel With(Action<MainViewModel>? pick)
        {
            var history = Before();
            var vm = Vm(history, () => Now);
            Assert.StartsWith("Fewer double commits", vm.GoalAsk);
            pick?.Invoke(vm);
            // From now on losses are about an empty tank, and double commits no longer tell them from wins.
            Add(history, Enumerable.Range(0, 60).Select(i => Game(Now.AddDays(-4).AddMinutes(20 * i), i % 2 == 0, 3, missed: 1, boost: i % 2 == 0 ? 4 : 40)));
            vm.Refresh();
            Assert.Equal("pct_zero_boost", vm.Focus!.Key);
            Assert.Equal(Boost, Assert.Single(vm.GoalChoices, c => c.Suggested).Key);
            return vm;
        }
        var follows = With(null);
        Assert.StartsWith("Less time on zero boost", follows.GoalAsk);
        Assert.Equal(Boost, Assert.Single(follows.GoalChoices, c => c.Picked).Key);
        var picked = With(vm => vm.PickGoalCommand.Execute(Accuracy));
        Assert.StartsWith("Better shot accuracy", picked.GoalAsk);
        Assert.Equal(Accuracy, Assert.Single(picked.GoalChoices, c => c.Picked).Key);
    }

    [Theory]
    [InlineData("just started", GoalStage.Running)]
    [InlineData("asking to end", GoalStage.Running)]
    [InlineData("ended", GoalStage.Offer)]
    [InlineData("put away", GoalStage.Offer)]
    public void Every_other_state_comes_back_from_disk_as_it_was_left(string state, GoalStage want)
    {
        var path = TempPath();
        var history = Before();
        var vm = Running(played: state switch { "just started" => 0, "put away" => 15, _ => 7 }, history: history, store: GoalStore.Load("epic:k", path));
        if (state == "asking to end") vm.AskEndGoalCommand.Execute(null);
        if (state is "ended" or "put away") vm.ClearGoalCommand.Execute(null);
        var again = Vm(history, () => Now, GoalStore.Load("epic:k", path));
        Assert.Equal((want, vm.GoalCount, vm.GoalSoFar, vm.GoalTitle, false), (again.GoalStage, again.GoalCount, again.GoalSoFar, again.GoalTitle, again.GoalEnding));
    }

    [Fact]
    public void A_locked_file_brings_no_offer_and_its_goal_is_back_once_it_can_be_read()
    {
        var path = TempPath();
        Running(played: 3, store: GoalStore.Load("epic:k", path));
        var was = File.ReadAllText(path);
        MainViewModel vm;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            vm = Vm(Before(), () => Start, GoalStore.Load("epic:k", path));
            vm.StartGoalCommand.Execute(null);
            vm.Refresh();
            Assert.Equal((GoalStage.Hidden, true), (vm.GoalStage, vm.ShowNextGame));
            vm.SavedGoal.SetPlayer("epic:k"); // the scan does this too
        }
        Assert.Equal(was, File.ReadAllText(path));
        vm.Refresh(); // the app does this every minute
        Assert.Equal((GoalStage.Running, "3 of 15 games"), (vm.GoalStage, vm.GoalCount));
        Assert.False(File.Exists(path + ".bad"));
        Assert.Equal(3, GoalStore.Load("epic:k", path).Goal!.Games.Count);
    }

    /// <summary>The player is worked out while the file is still unread: writing then would put "no goal" over the saved one.</summary>
    [Fact]
    public void Finding_the_player_does_not_write_over_a_goal_not_read_yet()
    {
        var path = TempPath();
        Running(played: 3, store: GoalStore.Load("epic:k", path));
        GoalStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) store = GoalStore.Load(null, path);
        Assert.True(store.Unread);
        store.SetPlayer("epic:k"); // free again, but not read yet
        store.ReadAgain();
        Assert.Equal((false, 3), (store.Unread, store.Goal!.Games.Count));
    }

    [Fact]
    public void Several_games_landing_together_past_the_fifteenth_leave_the_first_fifteen_played()
    {
        var history = Before();
        var vm = Running(played: 13, history: history);
        Add(history, Enumerable.Range(1, 3).Select(i => Game(Now.AddMinutes(10 * i), true, 9)).Reverse().Concat(GoalGames(15).Skip(13).Reverse()));
        vm.Refresh();
        Assert.Equal(GoalStage.Verdict, vm.GoalStage);
        Assert.Equal(GoalGames(15).Select(g => g.File), vm.SavedGoal.Goal!.Games.Select(g => g.File));
    }

    [Fact]
    public void Another_mode_neither_stops_the_goal_nor_ends_with_it()
    {
        var history = Before();
        Add(history, Before(12, 1).Games(1));
        var vm = Running(played: 14, history: history);
        vm.PickModeCommand.Execute(1);
        Assert.Equal(("Goal: fewer double commits · 2v2", "14 of 15 games"), (vm.GoalTitle, vm.GoalCount));
        Add(history, GoalGames(15));
        vm.Refresh();
        Assert.Equal((1, "↑ Improved", "Double commits: 4.9 a game before, 2.8 now."), (vm.Mode, vm.GoalMark, vm.GoalNumbers));
        vm.ClearGoalCommand.Execute(null);
        Assert.DoesNotContain(vm.GoalChoices, c => c.Key == Dc); // the next offer is about the mode on screen
        vm.StartGoalCommand.Execute(null);
        Assert.Equal(1, vm.SavedGoal.Goal!.Mode);
    }

    [Fact]
    public async Task A_new_player_drops_words_still_on_their_way()
    {
        var answer = new TaskCompletionSource<string>();
        var vm = Running(played: 15, ask: (_, _) => answer.Task);
        Assert.True(vm.GoalPending);
        vm.SavedGoal.SetPlayer("epic:k");
        vm.SavedGoal.SetPlayer("epic:other");
        await vm.OnPlayerChanged();
        answer.SetResult("Late.");
        await Task.Delay(50);
        Assert.Null(vm.SavedGoal.Goal);
        Assert.Equal((GoalStage.Offer, ""), (vm.GoalStage, vm.GoalVerdict));
    }

    [Theory]
    [InlineData(0, 0, GoalResult.NoChange)] // nothing to improve, and no division by zero
    [InlineData(0, 1, GoalResult.Worse)]
    [InlineData(3, 0, GoalResult.Improved)]
    public void A_zero_on_either_side_is_judged(double before, double after, GoalResult want) =>
        Assert.Equal(want, Goals.Judge(Goals.Stat(Dc), Flat(30, before), Flat(15, after)));

    [Fact]
    public void Shot_accuracy_is_not_offered_without_a_shot_and_a_goal_without_one_still_ends()
    {
        var history = GameHistory.InMemory();
        Add(history, Before(12).Games().Select(g => Game(Dashboard.PlayedAt(g)!.Value, g.Result == "W", 3, 0, 0)));
        Assert.DoesNotContain(Vm(history, () => Start).GoalChoices, c => c.Key == Accuracy);

        history = Before();
        var vm = Running(Accuracy, history: history);
        Add(history, GoalGames(15).Select(g => Game(Dashboard.PlayedAt(g)!.Value, g.Result == "W", 3, 0, 0)));
        vm.Refresh();
        Assert.Equal(("≈ No change", true), (vm.GoalMark, vm.GoalWorded));
        Assert.EndsWith("no shots now.", vm.GoalNumbers);
    }

    /// <summary>The app closed before the scan was through, so the history holds the newest games only. The next start must not judge those.</summary>
    [Fact]
    public void A_scan_cut_short_does_not_decide_the_verdict_on_the_next_start()
    {
        var path = TempPath();
        var history = Before();
        var vm = Running(played: 10, history: history, store: GoalStore.Load("epic:k", path));
        (vm.HistoryRead, vm.Scan) = (false, (0, 15));
        Add(history, Enumerable.Range(1, 10).Select(i => Game(Now.AddMinutes(10 * i), true, 9)));
        vm.Refresh();
        vm.EndScan(completed: false); // cancelled: another replay folder was picked
        vm.Refresh();
        Assert.Equal(GoalStage.Running, vm.GoalStage);

        var again = Vm(history, () => Now, GoalStore.Load("epic:k", path), read: false); // App.axaml.cs refreshes before the scan starts
        Assert.Equal(GoalStage.Running, again.GoalStage);
        again.Scan = (0, 5);
        Add(history, GoalGames(15).Skip(10));
        again.Refresh();
        again.EndScan(completed: true);
        Assert.Equal(GoalStage.Verdict, again.GoalStage);
        Assert.Equal(GoalGames(15).Select(g => g.File), again.SavedGoal.Goal!.Games.Select(g => g.File));
    }

    /// <summary>Two replays saved one after the other are read at the same time, and the second can be done first.</summary>
    [Fact]
    public async Task The_fifteenth_game_counts_when_the_sixteenth_is_read_first()
    {
        var store = GoalStore.InMemory();
        var history = Before();
        Running(played: 14, history: history, store: store);
        var reads = new Dictionary<string, TaskCompletionSource<RocketLeagueMetrics?>>();
        var vm = new MainViewModel(new Settings()) { History = history, HistoryRead = true, Clock = () => Now, SavedGoal = store, Analyze = (p, _) => (reads[p] = new()).Task };
        vm.Refresh();
        var (first, second) = (vm.OnReplaySaved("15"), vm.OnReplaySaved("16"));
        reads["16"].SetResult(Game(Now.AddMinutes(5), false, 9));
        await second;
        reads["15"].SetResult(GoalGame(Story.Improved, 14));
        await first;
        Assert.Equal(GoalResult.Improved, store.Goal!.Result); // decided as soon as the last read is in
        Assert.Equal(GoalGames(15).Select(g => g.File), store.Goal!.Games.Select(g => g.File));
    }

    /// <summary>The first scan reads the newest games first: a goal set while it runs must still be compared with the last 30.</summary>
    [Fact]
    public void A_goal_set_during_the_first_scan_gets_the_whole_baseline()
    {
        var all = Before().Games();
        var history = GameHistory.InMemory();
        Add(history, all.TakeLast(10));
        var vm = Vm(history, () => Start, read: false);
        vm.Scan = (10, 34);
        vm.Refresh();
        vm.StartGoalCommand.Execute(null); // does nothing, or is made good below
        Add(history, all);
        vm.Refresh();
        vm.EndScan(completed: true);
        vm.StartGoalCommand.Execute(null);
        Assert.Equal(30, vm.SavedGoal.Goal!.Baseline.Count);
    }

    /// <summary>The rule is "0.5 a game or more": 2.3 to 1.8 is exactly that, whatever binary fractions make of it.</summary>
    [Fact]
    public void Exactly_half_a_double_commit_is_enough()
    {
        static IReadOnlyList<GoalGame> Games(int n, int total) => // whole counts, as even as they get
            [.. Enumerable.Range(0, n).Select(i => new GoalGame($"{n}-{i}", Start, i % 2 == 0 ? "W" : "L", total / n + (i < total % n ? 1 : 0), 1))];
        var s = Goals.Stat(Dc);
        Assert.Equal(("2.3", "1.8"), (Goals.Format(s, Goals.Value(s, Games(30, 69))!.Value), Goals.Format(s, Goals.Value(s, Games(15, 27))!.Value)));
        Assert.Equal(GoalResult.Improved, Goals.Judge(s, Games(30, 69), Games(15, 27)));
    }

    /// <summary>15% counts from 15%, on every pair of numbers that far apart.</summary>
    [Fact]
    public void Exactly_fifteen_percent_is_enough()
    {
        for (var tenths = 40; tenths <= 200; tenths++) // 4.0 to 20.0 a game: 15% is over half a time
            Assert.Equal(GoalResult.Improved, Goals.Judge(Goals.Stat(Dc), Flat(30, tenths / 10.0), Flat(15, tenths * 0.085)));
    }

    /// <summary>One shuffle in four is the real order again. Summed another way round it differs in the last binary digit, and is still a tie.</summary>
    [Fact]
    public void Luck_that_does_exactly_as_well_counts_as_luck()
    {
        static GoalGame Win(double of) => new($"{of}", Start, "W", of, 1);
        Assert.Equal(GoalResult.NoChange, Goals.Judge(Goals.Stat(Boost), [Win(8.0), Win(8.1), Win(8.3)], [Win(2)]));
    }

    // ---- Decided only when everything is read ----

    [Theory]
    [InlineData("fails")]
    [InlineData("nobody")]
    [InlineData("hangs")]
    public async Task A_read_that_brings_nothing_does_not_hold_the_verdict_up(string how)
    {
        var history = Before();
        var store = GoalStore.InMemory();
        Running(played: 14, history: history, store: store);
        var clock = Now;
        var read = new TaskCompletionSource<RocketLeagueMetrics?>();
        var vm = new MainViewModel(new Settings()) { History = history, HistoryRead = true, Clock = () => clock, SavedGoal = store, Analyze = (_, _) => read.Task };
        var saving = vm.OnReplaySaved("x");
        Add(history, GoalGames(15));
        vm.Refresh();
        Assert.Equal(GoalStage.Running, vm.GoalStage);
        if (how == "hangs")
        {
            clock = Now.AddMinutes(4);
            vm.Refresh(); // the app does this every minute
        }
        else
        {
            if (how == "fails") read.SetException(new InvalidOperationException("broken")); else read.SetResult(null);
            await saving;
        }
        Assert.Equal(GoalStage.Verdict, vm.GoalStage);
    }

    /// <summary>Started while the scan ran, then the app closed: the next start still completes the "before".</summary>
    [Fact]
    public void An_open_baseline_is_completed_after_a_restart_and_then_never_moves()
    {
        var path = TempPath();
        var history = GameHistory.InMemory();
        Add(history, Before().Games().TakeLast(12));
        var vm = Vm(history, () => Start, GoalStore.Load("epic:k", path), read: false);
        vm.StartGoalCommand.Execute(null);
        vm.EndScan(completed: false);
        Assert.Equal(12, vm.SavedGoal.Goal!.Baseline.Count);

        var again = Vm(history, () => Now, GoalStore.Load("epic:k", path), read: false);
        Add(history, Before().Games());
        Add(history, GoalGames(2));
        again.EndScan(completed: true);
        Assert.Equal((30, false), (again.SavedGoal.Goal!.Baseline.Count, again.SavedGoal.Goal.BaselineOpen));
        Assert.DoesNotContain(again.SavedGoal.Goal.Baseline, g => g.At > Start);
        Assert.Equal("2 of 15 games", again.GoalCount);
        Add(history, Game(Start.AddHours(-1), false, 40));
        again.EndScan(completed: true);
        Assert.DoesNotContain(again.SavedGoal.Goal!.Baseline, g => g.Of == 40);
    }

    // ---- One fix at a time ----

    [Fact]
    public void One_v_one_marks_nothing_while_the_goal_is_about_a_teammate()
    {
        var history = Before();
        Add(history, Enumerable.Range(0, 8).Select(i => Game(Start.AddDays(-3).AddMinutes(20 * i), i % 2 == 0, 0, missed: i % 2 == 0 ? 1 : 6, teamSize: 1)));
        var vm = Running(history: history);
        vm.PickModeCommand.Execute(1);
        Assert.Null(vm.Focus);
        Assert.DoesNotContain(vm.Comparisons, c => c.Worst);
        Assert.DoesNotContain("Nothing stands out", vm.ComparisonHint); // something does, it is only not the goal
        vm.ClearGoalCommand.Execute(null);
        Assert.Equal("Missed shots", Assert.Single(vm.Comparisons, c => c.Worst).Label);
    }

    static (string System, JsonElement User) Read((string System, string User) prompt) => (prompt.System, JsonDocument.Parse(prompt.User).RootElement);

    /// <summary>A loss with six missed shots, more than on target: clearly the thing to fix, unless a goal is about something else.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public async Task A_take_on_another_stat_states_it_and_points_at_the_goal(int teamSize)
    {
        var vm = Running();
        var game = Game(Now, false, teamSize == 1 ? 0 : 2, shots: 1, missed: 6, teamSize: teamSize);
        var usual = Baseline.Compare(game, Before(teamSize: teamSize).Games(teamSize));
        Assert.Equal("missed_shots", GameCall.For(game, usual).Stat!.Key);
        (string, string) sent = default;
        using var http = new HttpClient();
        vm.Settings = new Settings { UseCopilot = true, CopilotTokenProtected = "t" };
        await CoachClient.AskAsync(http, vm, game, default, copilot: (s, u, _, _) => { sent = (s, u); return Task.FromResult("ok"); });
        var (system, user) = Read(sent);
        Assert.False(user.TryGetProperty("fix", out _));
        Assert.Equal("missed_shots", user.GetProperty("noticed").GetString());
        Assert.Contains("don't tell them to work on it", system);
        // Double commits need a teammate: in 1v1 there is nothing to advise.
        Assert.Equal(teamSize == 2, user.TryGetProperty("goal", out var goal) && goal.GetString() == Dc);
        Assert.Contains(teamSize == 2 ? "about that stat" : "Give no advice", system);

        // The goal's own stat, and no goal, are as before.
        var plain = CoachPrompt.Build(game, "John", usual: usual);
        Assert.Equal(plain, CoachPrompt.Build(game, "John", usual: usual, goal: "missed_shots"));
        Assert.Equal("missed_shots", Read(plain).User.GetProperty("fix").GetString());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public async Task A_summary_on_another_stat_states_it_and_points_at_the_goal(int teamSize)
    {
        var session = Baseline.Session([Game(Now, false, teamSize == 1 ? 0 : 2, shots: 1, missed: 6, teamSize: teamSize)], Before(teamSize: teamSize).Games(teamSize), TimeSpan.FromMinutes(6));
        Assert.Equal("missed_shots", session.Fix!.Stat.Key);
        (string, string) sent = default;
        using var http = new HttpClient();
        await CoachClient.AskSessionAsync(http, new Settings { UseCopilot = true }, null, session, default, goal: Running().GoalFix,
            copilot: (s, u, _, _) => { sent = (s, u); return Task.FromResult("ok"); });
        var (system, user) = Read(sent);
        Assert.False(user.TryGetProperty("fix", out _));
        Assert.Equal("missed_shots", user.GetProperty("noticed").GetProperty("stat").GetString());
        Assert.Equal(teamSize == 2, user.TryGetProperty("goal", out var goal) && goal.GetString() == Dc);
        Assert.Contains(teamSize == 2 ? "about that stat" : "Give no advice", system);
        Assert.Equal(CoachPrompt.BuildSession(session, "John"), CoachPrompt.BuildSession(session, "John", goal: "missed_shots"));
    }

    [Fact]
    public void Double_commits_while_behind_belong_to_a_double_commits_goal()
    {
        var game = Game(Now, false, 3);
        var call = new GameCall(CallKind.Fix, new StatVsUsual(Baseline.WhileBehind, "Double commits while behind", 3, 1, true, false));
        Assert.Equal(CoachPrompt.Build(game, "John", call: call), CoachPrompt.Build(game, "John", call: call, goal: Dc));
        Assert.Null(Running(played: 15).GoalFix); // over: the next fix may be another one
    }

    // ---- What is offered and said ----

    [Fact]
    public void A_stat_with_nothing_left_to_gain_is_not_offered()
    {
        var history = GameHistory.InMemory();
        // Not one double commit, every shot on target; one stray double commit in 30 games still reads "0.0 a game".
        Add(history, Before(30).Games().Select((g, i) => Game(Dashboard.PlayedAt(g)!.Value, g.Result == "W", i == 0 ? 1 : 0, shots: 3, missed: 0)));
        Assert.Equal(Boost, Assert.Single(Vm(history, () => Start).GoalChoices).Key);
    }

    static Goal Done(string stat, IReadOnlyList<GoalGame> before, IReadOnlyList<GoalGame> after) =>
        new(stat, 2, Start, before) { Games = after, Result = Goals.Judge(Goals.Stat(stat), before, after) };

    [Fact]
    public void No_shots_are_called_no_shots()
    {
        var goal = Done(Accuracy, Flat(30, 1, 2), Flat(15, 0, 0));
        Assert.Equal(GoalResult.NoChange, goal.Result);
        Assert.StartsWith("Not one shot in fifteen games", Goals.LocalVerdict(goal));
        var (system, user) = Read(CoachPrompt.BuildGoal(goal, "John"));
        Assert.Equal("no shots taken", user.GetProperty("after").GetString());
        Assert.Contains("no shots at all", system);
        Assert.DoesNotContain("could be luck", system);
    }

    [Theory]
    [InlineData(Dc, 1, 0.6, "Looks better, but by less than 0.5 a game.")]
    [InlineData(Boost, 4.5, 6, "Looks worse, but by less than 2 points.")]
    [InlineData(Dc, 10, 9, "Fifteen games and it hasn't moved.")]
    public void No_change_names_luck_only_when_luck_decided(string stat, double before, double after, string says)
    {
        var goal = Done(stat, Flat(30, before), Flat(15, after));
        Assert.Equal(GoalResult.NoChange, goal.Result);
        Assert.StartsWith(says, Goals.LocalVerdict(goal));
        Assert.Contains("by luck", Goals.LocalVerdict(Running(played: 15, story: Story.Lucky).SavedGoal.Goal!));
    }

    [Fact]
    public void The_reminder_offer_waits_while_the_goal_asks()
    {
        var vm = Vm(Before(), () => Now);
        Assert.True(vm is { GoalOffered: true, ReminderOffered: false });
        vm.ChooseGoalCommand.Execute(null); // picking another stat is still the offer
        Assert.False(vm.ReminderOffered);
        vm.DeclineGoalCommand.Execute(null);
        Assert.True(vm.ReminderOffered);
        vm.OfferGoalCommand.Execute(null); // "Set a 15-game goal"
        Assert.False(vm.ReminderOffered);
        Assert.False(vm.Settings.SaveReminderAsked);
        vm.DeclineGoalCommand.Execute(null);
        Assert.True(vm.ReminderOffered);

        vm = Running(played: 3);
        Assert.True(vm.ReminderOffered);
        vm.AskEndGoalCommand.Execute(null);
        Assert.False(vm.ReminderOffered);
        vm.KeepGoalCommand.Execute(null);
        Assert.True(vm.ReminderOffered);
        vm.Settings = vm.Settings with { SaveReminder = true };
        vm.StatsApi = StatsApiStage.NeedsRestart;
        vm.AskEndGoalCommand.Execute(null);
        Assert.True(vm is { ReminderAsCard: true, ReminderOffered: false }); // no question, so it may stand next to one

        Assert.True(Running(played: 15) is { GoalDone: true, ReminderOffered: false });
    }

    [Fact]
    public void The_reminder_offer_needs_games_and_one_answer()
    {
        Assert.False(new MainViewModel(new Settings()).ReminderOffered);

        var saves = 0;
        MainViewModel Offer()
        {
            var vm = new MainViewModel(new Settings()) { History = Before(8), Clock = () => Now, SaveSettings = () => saves++ };
            vm.Refresh();
            Assert.True(vm is { GoalStage: GoalStage.Hidden, ReminderOffered: true }); // too few games for a goal
            return vm;
        }
        var no = Offer();
        no.AnswerReminderCommand.Execute(false);
        Assert.True(no.Settings is { SaveReminder: false, SaveReminderAsked: true });
        Assert.Equal((false, 1), (no.ReminderOffered, saves));
        var yes = Offer();
        yes.AnswerReminderCommand.Execute(true);
        Assert.True(yes.Settings is { SaveReminder: true, SaveReminderAsked: true });
        Assert.False(yes.ReminderAsCard);
    }
}
