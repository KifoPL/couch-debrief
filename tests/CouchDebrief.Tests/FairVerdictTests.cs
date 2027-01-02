using System.Text.Json;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.DashboardFixture;

namespace CouchDebrief.Tests;

/// <summary>
/// What a game's take and a session's summary are about: a fix only when something went wrong, and never for a stat that went well
/// or a loss that came down to a teammate.
/// </summary>
public class FairVerdictTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    static readonly WinLossStat MissedFocus = new("missed_shots", "Missed shots", 1, 2, true);

    /// <summary>Six wins and six losses per mode, on earlier days: 3 double commits a win and 5 a loss, 2 missed shots in both.</summary>
    static readonly RocketLeagueMetrics[] Past =
        [.. from size in new[] { 1, 2, 3 } from i in Enumerable.Range(0, 12) let win = i % 2 == 0
            select Game(Now.AddDays(-2 - i).AddHours(-size), win, dc: win ? 3 : 5, missed: 2, teamSize: size)];

    static GameVsUsual Usual(RocketLeagueMetrics g) => Baseline.Compare(g, Past);
    static GameCall Call(RocketLeagueMetrics g, WinLossStat? focus = null) => GameCall.For(g, Usual(g), focus);
    static JsonElement Json(string user) => JsonDocument.Parse(user).RootElement;

    static readonly string[] Advice = ["one concrete thing", "with the advice", "one thing to fix", "piece of advice", "the stat named in fix", "to the advice"];

    /// <summary>The prompt of every coach, and in every shape and joke (the game's length picks those).</summary>
    static IEnumerable<(string System, string User)> Prompts(Func<CoachId, int, (string, string)> build) =>
        from coach in Enum.GetValues<CoachId>() from i in Enumerable.Range(0, 24) select build(coach, i);

    static void NoAdvice(string system)
    {
        Assert.Contains("Correct nothing", system);
        Assert.All(Advice, a => Assert.DoesNotContain(a, system));
    }

    // ---- One game ----

    /// <summary>The reported game: a 6-4 win, 8 of 8 on target, told to aim better because missed shots was the long-term focus.</summary>
    [Fact]
    public void A_win_with_nothing_wrong_is_keep_it_up_and_the_prompt_never_asks_for_advice()
    {
        var game = Game(Now, win: true, shots: 8, missed: 0, dc: 2);
        var call = Call(game, MissedFocus);
        Assert.Equal((CallKind.KeepItUp, "missed_shots"), (call.Kind, call.Stat!.Key));

        foreach (var (system, user) in Prompts((tone, i) => CoachPrompt.Build(game with { LengthSeconds = 300 + i }, "John", tone, Usual(game), MissedFocus)))
        {
            NoAdvice(system);
            Assert.False(Json(user).TryGetProperty("focus", out _));
            Assert.False(Json(user).TryGetProperty("fix", out _));
            Assert.Equal("missed_shots", Json(user).GetProperty("went_well").GetString());
        }
    }

    [Fact]
    public void A_win_with_more_shots_off_target_than_on_still_gets_the_fix()
    {
        var game = Game(Now, win: true, shots: 3, missed: 5);
        var call = Call(game);
        Assert.Equal((CallKind.Fix, "missed_shots"), (call.Kind, call.Stat!.Key));
        var (system, user) = CoachPrompt.Build(game, "John", usual: Usual(game), focus: MissedFocus);
        Assert.Contains("give one concrete thing to try next", system);
        Assert.Equal("missed_shots", Json(user).GetProperty("fix").GetString());
        Assert.Equal("missed_shots", Json(user).GetProperty("focus").GetProperty("stat").GetString());
    }

    [Fact]
    public void The_approved_win_with_five_double_commits_against_a_usual_two_is_a_fix()
    {
        var usual = new GameVsUsual(true, 20, [new("double_commits", "Double commits", 5, 2.2, true, false)]);
        Assert.Equal(CallKind.Fix, GameCall.For(Game(Now, win: true, dc: 5), usual).Kind);
    }

    [Fact]
    public void A_loss_clean_on_the_focus_is_never_told_to_fix_it()
    {
        var clean = Call(Game(Now, win: false, missed: 0, dc: 5), MissedFocus);
        Assert.Equal((CallKind.CleanLoss, "missed_shots"), (clean.Kind, clean.Stat!.Key));

        var other = Game(Now, win: false, missed: 0, dc: 9);
        Assert.Equal("double_commits", Call(other, MissedFocus).Stat!.Key);
        Assert.False(Json(CoachPrompt.Build(other, "John", usual: Usual(other), focus: MissedFocus).User).TryGetProperty("focus", out _));

        // the focus is still the fix when this game really had it
        var had = Call(Game(Now, win: false, missed: 2, dc: 5), MissedFocus);
        Assert.Equal((CallKind.Fix, "missed_shots"), (had.Kind, had.Stat!.Key));
    }

    [Theory]
    [InlineData(3, 0, 0, true)]
    [InlineData(3, 2, 1, true)]
    [InlineData(2, 0, 0, false)] // too few to say
    [InlineData(3, 4, 0, false)] // he put more on target than off
    [InlineData(5, 0, 2, false)] // not three times mine
    public void A_teammate_who_missed_far_more_is_tough_luck(double missed, double onTarget, double mine, bool teammate)
    {
        var call = Call(Game(Now, win: false, missed: mine, mateMissed: missed, mateShots: onTarget));
        Assert.Equal(teammate, call.Kind == CallKind.TeammateMissed);
        Assert.Equal(teammate, call.OnTeammate);
        if (teammate) Assert.Equal((missed, mine), (call.Teammate, call.Mine));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_teammate_who_left_or_stood_still_is_tough_luck_in_2v2_and_3v3(int size)
    {
        Assert.Equal(CallKind.TeammateLeft, Call(Game(Now, win: false, dc: 9, mateMinutes: 3.7, teamSize: size)).Kind);
        Assert.False(Call(Game(Now, win: false, mateMinutes: 3.8, teamSize: size)).OnTeammate); // 76% of my time
        Assert.Equal(CallKind.TeammateIdle, Call(Game(Now, win: false, dc: 9, mateIdle: 20, teamSize: size)).Kind);
        Assert.False(Call(Game(Now, win: false, mateIdle: 19, teamSize: size)).OnTeammate);
        Assert.Equal(CallKind.TeammateMissed, Call(Game(Now, win: false, missed: 1, mateMissed: 4, teamSize: size)).Kind);
        // a win is never about the teammate, and one won short-handed is never corrected
        Assert.Equal(CallKind.KeepItUp, Call(Game(Now, win: true, dc: 9, mateMinutes: 1, teamSize: size)).Kind);
    }

    [Fact]
    public void In_1v1_a_loss_is_never_about_a_teammate()
    {
        var game = Game(Now, win: false, missed: 0, teamSize: 1);
        var crowded = game with
        {
            Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(game.Players)
                { ["ghost"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = 0.1, ["missed_shots"] = 9, ["idle_seconds"] = 99 } },
        };
        Assert.False(Call(crowded).OnTeammate);
    }

    [Theory]
    [InlineData(true, 4, 1, CallKind.KeepItUp)]
    [InlineData(true, 5, 1, CallKind.Fix)]
    [InlineData(false, 2, 1, CallKind.CleanLoss)]
    [InlineData(false, 3, 1, CallKind.Fix)]
    [InlineData(false, 1, 2, CallKind.Fix)] // missed shots
    public void With_few_earlier_games_fixed_limits_decide(bool win, double dc, double missed, CallKind kind)
    {
        var game = Game(Now, win, dc: dc, missed: missed);
        Assert.Equal(kind, GameCall.For(game).Kind);
        // four earlier games with these very numbers are not a usual to go by yet
        var four = Enumerable.Range(1, 4).Select(i => Game(Now.AddDays(-i), win, dc: dc, missed: missed)).ToList();
        Assert.Equal(kind, GameCall.For(game, Baseline.Compare(game, four)).Kind);
    }

    /// <summary>Regression: "↑ Better" next to advice, because the focus, a fixed limit or "more off target than on" overruled the comparison.</summary>
    [Theory]
    [InlineData(false, 2, 4, 8, 5, true)] // the focus
    [InlineData(false, 2, 4, 3, 6, false)] // the fixed limits of a new player
    [InlineData(false, 3, 2, 8, 6, false)] // more off target than on
    [InlineData(true, 3, 2, 8, 5, false)]
    public void A_stat_better_than_usual_is_never_the_fix(bool win, double missed, double shots, int games, double usual, bool focus)
    {
        var game = Game(Now, win, dc: 2, missed: missed, shots: shots);
        var past = Enumerable.Range(1, games).Select(i => Game(Now.AddDays(-i), win, dc: 2, missed: usual, shots: 4)).ToList();
        var vs = Baseline.Compare(game, past);
        var call = GameCall.For(game, vs, focus ? MissedFocus : null);
        Assert.Equal((win ? CallKind.KeepItUp : CallKind.CleanLoss, "missed_shots", "↑ Better"), (call.Kind, call.Stat!.Key, call.Mark(vs)));

        // the session: judged there, and with a fix called earlier on the same game
        foreach (var made in new[] { null, new GameCall(CallKind.Fix, call.Stat) })
        {
            var s = Baseline.Session([game], past, TimeSpan.FromMinutes(6), _ => made);
            Assert.Null(s.Fix);
            Assert.Equal("missed_shots", s.WentWell!.Stat.Key);
        }
    }

    /// <summary>Regression: 3% on zero boost against a usual 2% was the thing to fix.</summary>
    [Theory]
    [InlineData(3, 2, CallKind.CleanLoss)]
    [InlineData(5, 4, CallKind.Fix)]
    public void A_tiny_percentage_is_never_the_fix(double now, double usual, CallKind kind)
    {
        var vs = new GameVsUsual(false, 20, [new("pct_zero_boost", "Time on zero boost", now, usual, true, true)]);
        Assert.True(vs.Stats[0].Worse);
        Assert.Equal(kind, GameCall.For(Game(Now, win: false), vs).Kind);
    }

    [Fact]
    public void No_rule_ever_fixes_a_stat_that_beat_the_usual_game()
    {
        foreach (var win in new[] { true, false })
            foreach (var games in new[] { 1, 4, 5, 8 })
                foreach (var usual in new[] { 0, 2, 4, 7, 12 })
                    for (var n = 0; n < 12; n++)
                    {
                        var game = Game(Now, win, dc: n, missed: n, shots: 1);
                        var vs = Baseline.Compare(game, [.. Enumerable.Range(1, games).Select(i => Game(Now.AddDays(-i), win, dc: usual, missed: usual))]);
                        foreach (var key in new[] { "missed_shots", "double_commits", "dc_behind" })
                        {
                            var call = GameCall.For(game, vs, MissedFocus with { Key = key });
                            Assert.False(call.Kind == CallKind.Fix && call.Stat!.Better, $"{win} {games}x{usual} {n} {key}");
                        }
                    }
    }

    /// <summary>Regression: whiffs always went out, and without earlier games so did every other count of mistakes.</summary>
    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 1)] // the teammate left
    public void A_no_fix_prompt_carries_no_mistakes_that_nothing_marks_as_fine(bool win, double mateMinutes)
    {
        var plain = Game(Now, win, dc: 2, missed: 1, mateMinutes: mateMinutes);
        RocketLeagueMetrics With(double whiffs) => plain with
        {
            Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(plain.Players)
                { ["me"] = new Dictionary<string, double>(plain.Players["me"]) { ["whiffs"] = whiffs } },
        };
        string[] mistakes = ["double_commits", "dc_behind", "missed_shots", "shot_attempts", "pct_zero_boost"];

        foreach (var usual in new[] { null, Baseline.Compare(plain, []) })
        {
            var first = Json(CoachPrompt.Build(With(4), "John", usual: usual).User);
            Assert.All([.. mistakes, "whiffs"], k => Assert.False(first.TryGetProperty(k, out _), k));
            Assert.Equal(2, first.GetProperty("shots").GetDouble());
        }
        var known = Json(CoachPrompt.Build(With(4), "John", usual: Usual(plain)).User); // fewer than usual, or about the same
        Assert.All(mistakes, k => Assert.Equal(k != "dc_behind", known.TryGetProperty(k, out _))); // while behind: only ever as the fix
        Assert.False(known.TryGetProperty("whiffs", out _));
        Assert.Equal(0, Json(CoachPrompt.Build(With(0), "John").User).GetProperty("whiffs").GetDouble());

        var session = Json(CoachPrompt.BuildSession(Baseline.Session([Game(Now, true, dc: 2, missed: 0)], [], TimeSpan.FromMinutes(6)), "John").User).GetProperty("tonights_wins");
        Assert.All(["double_commits", "dc_behind", "pct_zero_boost"], k => Assert.False(session.TryGetProperty(k, out _), k));
        Assert.Equal(0, session.GetProperty("missed_shots").GetDouble());
    }

    [Fact]
    public void A_fix_prompt_still_carries_every_number_but_double_commits_while_behind()
    {
        var json = Json(CoachPrompt.Build(Game(Now, win: true, dc: 6, missed: 1), "John").User);
        Assert.All(["double_commits", "missed_shots", "shot_attempts", "pct_zero_boost"], k => Assert.True(json.TryGetProperty(k, out _), k));
        Assert.False(json.TryGetProperty("dc_behind", out _));
    }

    public static TheoryData<string, CallKind, string> Teammates => new()
    {
        { "left", CallKind.TeammateLeft, "Your teammate left before the end." },
        { "idle", CallKind.TeammateIdle, "Your teammate stood still for 48 seconds." },
        { "missed", CallKind.TeammateMissed, "Missed shots: your teammate 5, you 1." },
    };

    [Theory]
    [MemberData(nameof(Teammates))]
    public void A_teammate_loss_says_what_happened_names_nobody_and_corrects_nothing(string what, CallKind kind, string line)
    {
        var game = what switch
        {
            "left" => Game(Now, win: false, dc: 9, mateMinutes: 1),
            "idle" => Game(Now, win: false, dc: 9, mateIdle: 48),
            _ => Game(Now, win: false, dc: 9, mateMissed: 5),
        };
        var (vs, call) = (Usual(game), Call(game, MissedFocus));
        Assert.Equal((kind, "Tough luck", line), (call.Kind, call.Mark(vs), call.Line(vs)));
        foreach (var (system, user) in Prompts((tone, i) => CoachPrompt.Build(game with { LengthSeconds = 300 + i }, "John", tone, vs, MissedFocus)))
        {
            NoAdvice(system);
            Assert.Contains("no name, no insult, no guess at why", system);
            Assert.DoesNotContain("double_commits", user); // worse than usual, so it stays out
            Assert.DoesNotContain("\"mate\"", user);
        }
    }

    [Fact]
    public void A_no_fix_prompt_leaves_out_what_was_worse_than_usual_even_as_a_sum()
    {
        var game = Game(Now, win: true, shots: 8, missed: 3); // three against a usual two: worse, not clearly bad
        var json = Json(CoachPrompt.Build(game, "John", usual: Usual(game)).User);
        Assert.All(["missed_shots", "usual_missed_shots", "shot_attempts"], k => Assert.False(json.TryGetProperty(k, out _), k));
        Assert.Equal(8, json.GetProperty("shots").GetDouble());
    }

    /// <summary>The line, its chip and the prompt follow the call's stat, whatever stood out most.</summary>
    [Fact]
    public void The_line_names_only_the_calls_stat()
    {
        foreach (var win in new[] { true, false })
            for (var dc = 0; dc < 10; dc++)
                for (var missed = 0; missed < 8; missed++)
                {
                    var game = Game(Now, win, dc: dc, missed: missed, shots: 4);
                    var (vs, call) = (Usual(game), Call(game, MissedFocus));
                    var line = call.Line(vs);
                    foreach (var s in vs.Stats.Where(s => s.Key != call.Stat?.Key && !(call.Stat?.Label.StartsWith(s.Label) ?? false)))
                        Assert.DoesNotContain(s.Label, line, StringComparison.OrdinalIgnoreCase);
                    if (call.Stat is { } stat) Assert.Contains(stat is { Praise: true, PerfectShots: > 0 } ? "4 of 4 shots on target" : stat.Label, line, StringComparison.OrdinalIgnoreCase);
                    var json = Json(CoachPrompt.Build(game, "John", usual: vs, focus: MissedFocus).User);
                    Assert.Equal(call.Kind == CallKind.Fix, json.TryGetProperty("fix", out var fix));
                    if (call.Kind == CallKind.Fix) Assert.Equal(call.Stat!.Key, fix.GetString());
                }
    }

    // ---- The window follows the call ----

    sealed class Night
    {
        public DateTime Clock = Now;
        public readonly List<SessionVsUsual> Asked = [];
        public required MainViewModel Vm;
    }

    /// <summary>The Next game sentence is up: in its own strip, or on top of the 15-game goal offer that takes its place.</summary>
    static bool NamesAFix(MainViewModel vm) => vm.ShowNextGame || vm.GoalKeepsFix;

    /// <summary>The app with the past above, Rocket League running, and <paramref name="games"/> saved one after another.</summary>
    static Task<Night> Play(params RocketLeagueMetrics[] games) => Play(null, games);

    /// <param name="pinned">The mode picked on the dashboard before the first game is saved.</param>
    static async Task<Night> Play(int? pinned, RocketLeagueMetrics[] games)
    {
        Night night = null!;
        var history = GameHistory.InMemory();
        foreach (var g in Past) history.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        // missed shots tell the losses apart, so there is always a long-term fix to hide or show
        for (var i = 0; i < 4; i++) history.Add(Game(Now.AddDays(-20 - i), win: false, dc: 5, missed: 12), Now.AddDays(-20 - i).ToUniversalTime());
        night = new()
        {
            Vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
            {
                History = history, Clock = () => night.Clock, GameStartedAt = DashboardFixture.Started(Dashboard.PlayedAt(games[0])!.Value.AddMinutes(-10)), Debriefs = new InMemoryDebriefStore(),
                Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(games.Single(g => g.File == path)),
                AskCoach = (_, _, _) => Task.FromResult("Take."),
                AskSession = (s, _, _) => { night.Asked.Add(s); return Task.FromResult("Summary."); },
            },
        };
        if (pinned is { } mode) { night.Vm.Refresh(); night.Vm.PickModeCommand.Execute(mode); }
        night.Vm.GameRunning = true;
        foreach (var g in games)
        {
            night.Clock = Dashboard.PlayedAt(g)!.Value;
            await night.Vm.OnReplaySaved(g.File);
        }
        night.Clock = Now;
        night.Vm.Refresh();
        Assert.Equal(pinned is null ? "missed_shots" : "double_commits", night.Vm.Focus!.Key);
        return night;
    }

    [Fact]
    public async Task A_no_fix_take_hides_the_next_game_strip_for_45_minutes_and_a_fix_does_not()
    {
        var n = await Play(Game(Now.AddMinutes(-6), win: true, shots: 8, missed: 0));
        Assert.True(n.Vm.HeroTakes);
        Assert.False(n.Vm.ShowsFix);
        Assert.False(NamesAFix(n.Vm));
        Assert.Equal(("win", "proud"), (n.Vm.JohnReaction, n.Vm.HeroPose));

        n.Clock = Now.AddMinutes(-6) + MainViewModel.TakeHold;
        var told = new List<string?>();
        n.Vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        n.Vm.Refresh();
        Assert.True(NamesAFix(n.Vm));
        Assert.Contains(nameof(MainViewModel.ShowNextGame), told); // the strip on its own, under ten games
        Assert.Contains(nameof(MainViewModel.GoalKeepsFix), told);
        Assert.Contains(nameof(MainViewModel.ShowsFix), told);

        var fix = await Play(Game(Now.AddMinutes(-6), win: true, shots: 3, missed: 5));
        Assert.True(fix.Vm.HeroTakes && NamesAFix(fix.Vm));
    }

    [Fact]
    public async Task After_a_loss_with_nothing_to_fix_john_watches_and_is_shocked_instead_of_disappointed()
    {
        foreach (var game in new[] { Game(Now.AddMinutes(-6), win: false, missed: 0), Game(Now.AddMinutes(-6), win: false, mateMinutes: 1) })
        {
            var n = await Play(game);
            Assert.Equal(("watching", "shocked"), (n.Vm.JohnReaction, n.Vm.HeroPose));
        }
        var fix = await Play(Game(Now.AddMinutes(-6), win: false, dc: 9));
        Assert.Equal(("loss", "unimpressed"), (fix.Vm.JohnReaction, fix.Vm.HeroPose));
    }

    [Fact]
    public async Task The_card_and_the_shared_text_say_tough_luck_without_a_name()
    {
        var n = await Play(Game(Now.AddMinutes(-6), win: false, mateMissed: 5));
        Assert.Equal(("Tough luck", "Missed shots: your teammate 5, you 1."), (n.Vm.Latest!.VerdictMark, n.Vm.Latest.Verdict));
        Assert.False(n.Vm.Latest.VerdictBetter);
        Assert.Equal("Loss 1–3 · Missed shots: your teammate 5, you 1.", n.Vm.HeroShare!.Game);
    }

    /// <summary>Regression: with another mode pinned on the dashboard, the coach was given that mode's focus for this game.</summary>
    [Fact]
    public async Task A_game_gets_the_focus_of_its_own_mode_whatever_the_dashboard_shows()
    {
        var n = await Play(Game(Now.AddMinutes(-6), win: true));
        n.Vm.PickModeCommand.Execute(3);
        Assert.Equal("double_commits", n.Vm.Focus!.Key);
        Assert.Equal("missed_shots", n.Vm.FocusFor(n.Vm.Latest!.Game!)!.Key);
        Assert.Same(n.Vm.Focus, n.Vm.FocusFor(Game(Now, win: true, teamSize: 3)));
    }

    /// <summary>A loss that only the long-term focus makes a fix: its call, the summary and both after a restart use its own mode's focus.</summary>
    [Fact]
    public async Task With_another_mode_pinned_the_call_the_summary_and_the_restored_session_keep_the_games_own_focus()
    {
        var n = await Play(3, [T(10, false, dc: 5, missed: 6)]); // six is this player's usual loss, his wins have two
        Assert.Equal((CallKind.Fix, "missed_shots"), (n.Vm.Latest!.Call!.Kind, n.Vm.Latest.Call.Stat!.Key));
        n.Vm.GameRunning = false;
        Assert.Equal("missed_shots", Assert.Single(n.Asked).Fix!.Stat.Key);

        var again = new MainViewModel(n.Vm.Settings) { History = n.Vm.History, Debriefs = n.Vm.Debriefs, Clock = () => Now };
        again.Refresh();
        again.PickModeCommand.Execute(3);
        again.Restore();
        Assert.Equal((CallKind.Fix, "missed_shots"), (again.Latest!.Call!.Kind, again.Latest.Call.Stat!.Key));
        Assert.Equal("missed_shots", again.Summary!.Fix!.Stat.Key);
    }

    // ---- The session ----

    static RocketLeagueMetrics T(int minutesAgo, bool win, double dc = 3, double missed = 2, double shots = 8, double mateMinutes = 5, double mateMissed = 0, int teamSize = 2) =>
        Game(Now.AddMinutes(-minutesAgo), win, dc: dc, missed: missed, shots: shots, mateMinutes: mateMinutes, mateMissed: mateMissed, teamSize: teamSize);

    static SessionVsUsual Session(params RocketLeagueMetrics[] games) => Baseline.Session(games, [.. Past, .. games], TimeSpan.FromMinutes(40));

    static readonly StatVsUsual AnyDc = new("double_commits", "Double commits", 9, 3, true, false), AnyMissed = new("missed_shots", "Missed shots", 6, 2, true, false);

    /// <summary>The session with these calls already made on its games.</summary>
    static SessionVsUsual Called(params (RocketLeagueMetrics Game, GameCall Call)[] games) =>
        Baseline.Session([.. games.Select(g => g.Game)], Past, TimeSpan.FromMinutes(40), g => games.Single(x => x.Game == g).Call);

    static void SessionWithoutAdvice(SessionVsUsual s)
    {
        Assert.Null(s.Fix);
        foreach (var (system, user) in Prompts((tone, i) => CoachPrompt.BuildSession(s with { Played = TimeSpan.FromMinutes(40 + i) }, "John", tone)))
        {
            NoAdvice(system);
            var json = Json(user);
            Assert.False(json.TryGetProperty("fix", out _));
            foreach (var (name, group) in new[] { ("tonights_wins", s.InWins), ("tonights_losses", s.InLosses) })
                foreach (var worse in group?.Stats.Where(x => x.Worse) ?? [])
                {
                    Assert.False(json.GetProperty(name).TryGetProperty(worse.Key, out _), worse.Key);
                    Assert.False(json.GetProperty(name).TryGetProperty($"usual_{worse.Key}", out _), worse.Key);
                }
        }
    }

    [Fact]
    public void A_session_with_nothing_to_fix_asks_for_nothing_and_hides_what_was_worse()
    {
        var s = Session(T(30, true, dc: 4), T(20, true, dc: 4), T(10, false, dc: 5));
        Assert.Contains(s.InWins!.Stats, x => x is { Key: "double_commits", Worse: true }); // four against three: worse, not a fix
        SessionWithoutAdvice(s);
    }

    [Fact]
    public void A_stat_that_went_well_all_session_is_praise_never_the_fix()
    {
        var s = Session(T(30, true, missed: 0), T(20, true, missed: 0));
        SessionWithoutAdvice(s);
        Assert.Equal("missed_shots", s.WentWell!.Stat.Key);
        var well = Json(CoachPrompt.BuildSession(s, "John").User).GetProperty("went_well");
        Assert.Equal(("missed_shots", "tonights_wins"), (well.GetProperty("stat").GetString(), well.GetProperty("games").GetString()));
    }

    [Fact]
    public void One_bad_game_is_not_the_fix_when_the_session_average_beat_the_usual()
    {
        var s = Session(T(40, true, missed: 4, shots: 3), T(30, true, missed: 0), T(20, true, missed: 0), T(10, true, missed: 0));
        Assert.Equal(CallKind.Fix, Call(T(40, true, missed: 4, shots: 3)).Kind);
        Assert.True(s.InWins!.Stats.Single(x => x.Key == "missed_shots").Better);
        SessionWithoutAdvice(s);
    }

    [Fact]
    public void The_stat_most_games_had_to_fix_is_the_sessions_fix()
    {
        var s = Session(T(40, false, dc: 9), T(30, false, dc: 9), T(20, false, dc: 5, missed: 6, shots: 2));
        Assert.Equal((false, "double_commits"), (s.Fix!.Win, s.Fix.Stat.Key));
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            var (system, user) = CoachPrompt.BuildSession(s, "John", coach);
            Assert.Contains("give one concrete thing to work on", system);
            Assert.EndsWith(CoachPrompt.Manner(coach, CoachPrompt.Moment.Fix), system);
            var fix = Json(user).GetProperty("fix");
            Assert.Equal(("double_commits", "tonights_losses"), (fix.GetProperty("stat").GetString(), fix.GetProperty("games").GetString()));
            Assert.False(Json(user).TryGetProperty("went_well", out _));
        }
    }

    [Fact]
    public void Tied_fixes_go_to_the_worse_average_and_wins_and_losses_count_apart()
    {
        GameCall dc = new(CallKind.Fix, AnyDc), missed = new(CallKind.Fix, AnyMissed);
        // one each in the losses: missed shots average four against two, double commits seven against five
        Assert.Equal("missed_shots", Called((T(30, false, dc: 9, missed: 2), dc), (T(20, false, dc: 5, missed: 6), missed)).Fix!.Stat.Key);
        // two wins with it beat one loss with it
        var s = Called((T(40, true, dc: 6), dc), (T(30, true, dc: 6), dc), (T(20, false, missed: 6), missed));
        Assert.Equal((true, "double_commits"), (s.Fix!.Win, s.Fix.Stat.Key));
        // equally often and equally far off: the losses
        s = Called((T(40, true, missed: 6), missed), (T(20, false, missed: 6), missed));
        Assert.False(s.Fix!.Win);
    }

    [Fact]
    public void Losses_that_came_down_to_a_teammate_stay_in_the_record_and_out_of_the_numbers()
    {
        var s = Session(T(30, false, dc: 9, mateMinutes: 1), T(20, false, dc: 9, missed: 1, mateMissed: 5));
        Assert.Equal((0, 2, 2), (s.Wins, s.Losses, s.TeammateLosses));
        Assert.Null(s.InLosses);
        SessionWithoutAdvice(s);
        var (system, user) = CoachPrompt.BuildSession(s, "John");
        Assert.Equal(2, Json(user).GetProperty("teammate_losses").GetInt32());
        Assert.False(Json(user).TryGetProperty("tonights_losses", out _));
        Assert.DoesNotContain("double_commits", user);
        Assert.Contains("no name, no insult and no guess at why", system);
    }

    [Fact]
    public void A_teammate_loss_does_not_water_down_or_feed_the_fix()
    {
        var s = Session(T(30, false, dc: 20, mateMinutes: 1), T(20, false, dc: 9));
        Assert.Equal(9, s.InLosses!.Stats.Single(x => x.Key == "double_commits").This);
        Assert.Equal("double_commits", s.Fix!.Stat.Key);
        Assert.False(Json(CoachPrompt.BuildSession(s, "John").User).TryGetProperty("teammate_losses", out _)); // not next to a fix
    }

    [Theory]
    [InlineData(1, 1, true)] // half
    [InlineData(1, 2, false)]
    public void Teammates_are_mentioned_only_from_half_of_the_losses(int theirs, int mine, bool mentioned)
    {
        var s = Session([.. Enumerable.Range(0, theirs).Select(i => T(50 + i * 7, false, mateMinutes: 1)), .. Enumerable.Range(0, mine).Select(i => T(10 + i * 7, false, dc: 5))]);
        SessionWithoutAdvice(s);
        var (system, user) = CoachPrompt.BuildSession(s, "John");
        Assert.Equal(mentioned, Json(user).TryGetProperty("teammate_losses", out _));
        Assert.Equal(mentioned, system.Contains("weren't on the player"));
    }

    [Fact]
    public void Only_the_main_modes_calls_choose_the_fix_and_the_record_counts_every_game()
    {
        var s = Session(T(50, true, missed: 0, teamSize: 1), T(40, false, missed: 0, teamSize: 1), T(30, true, dc: 9), T(20, false, mateMinutes: 1, teamSize: 3));
        Assert.Equal((2, 2, 0), (s.Wins, s.Losses, s.TeammateLosses));
        Assert.Null(s.Fix); // the bad game was the one 2v2
        SessionWithoutAdvice(s);
    }

    // ---- The session on screen ----

    [Fact]
    public async Task The_tonight_strip_names_the_stat_the_prompt_names_and_the_face_follows_the_fix()
    {
        var fix = await Play(T(30, false, dc: 9, missed: 0), T(20, false, dc: 9, missed: 0), T(10, true));
        fix.Vm.GameRunning = false;
        Assert.Equal("double_commits", Assert.Single(fix.Asked).Fix!.Stat.Key); // missed shots moved further, the good way
        Assert.StartsWith("Double commits in tonight's losses: 9 a game, your usual loss has 5", fix.Vm.SummaryLine);
        Assert.Equal("unimpressed", fix.Vm.SessionMood);
        Assert.True(NamesAFix(fix.Vm));

        var well = await Play(T(30, false, dc: 5, missed: 0));
        well.Vm.GameRunning = false;
        Assert.Null(well.Asked[0].Fix);
        Assert.Equal("Shots on target in tonight's losses: 8 of 8.", well.Vm.SummaryLine);
        Assert.Equal("shocked", well.Vm.SessionMood);
        Assert.Equal("shocked", well.Vm.HeroPose);
    }

    /// <summary>Regression: under the summary the window showed the smug idle face, even after a lost session, while the tray had the right one.</summary>
    [Theory]
    [InlineData("W", "proud", "win")]
    [InlineData("L", "shocked", "watching")]
    [InlineData("bad L", "unimpressed", "loss")]
    [InlineData("W L", "smug", null)]
    public async Task Under_a_summary_the_window_and_the_tray_wear_the_same_mood_for_45_minutes(string games, string tray, string? window)
    {
        var n = await Play(games switch
        {
            "W" => [T(10, true, missed: 0)],
            "L" => [T(10, false, dc: 5, missed: 0)],
            "bad L" => [T(10, false, dc: 9, missed: 0)],
            _ => [T(20, true), T(10, false, dc: 5, missed: 0)],
        });
        n.Vm.GameRunning = false;
        Assert.Equal((tray, window), (n.Vm.HeroPose, n.Vm.JohnReaction));

        n.Clock = Now + MainViewModel.TakeHold - TimeSpan.FromMinutes(1);
        n.Vm.Refresh();
        Assert.Equal((tray, window), (n.Vm.HeroPose, n.Vm.JohnReaction));

        n.Clock = Now + MainViewModel.TakeHold;
        var told = new List<string?>();
        n.Vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        n.Vm.Refresh();
        Assert.Null(n.Vm.JohnReaction);
        Assert.Equal(n.Vm.Mood.ToString().ToLowerInvariant(), n.Vm.HeroPose);
        Assert.Contains(nameof(MainViewModel.JohnReaction), told);
        Assert.Contains(nameof(MainViewModel.HeroPose), told);
        Assert.Single(n.Vm.Talk, t => t is TalkSummary { Ready: true, Text: "Summary." }); // it stays where it was said
        Assert.Equal(n.Vm.Coach, Assert.IsType<TalkNow>(n.Vm.Newest()).Text); // and his usual line comes under it
    }

    /// <summary>What the app asks with: the card's own comparison and call, and the focus of the game's mode, not the pinned one.</summary>
    [Fact]
    public async Task The_app_asks_about_a_game_with_its_cards_numbers_and_call_and_its_own_modes_focus()
    {
        var n = await Play(3, [T(10, false, dc: 5, missed: 6)]);
        var entry = n.Vm.Latest!;
        n.Vm.Settings = new Settings { UseCopilot = true, CopilotTokenProtected = "t" };
        async Task<(string, string)> Ask()
        {
            (string, string) sent = default;
            using var http = new HttpClient();
            await CoachClient.AskAsync(http, n.Vm, entry.Game!, default, copilot: (system, user, _, _) => { sent = (system, user); return Task.FromResult("ok"); });
            return sent;
        }
        var focus = n.Vm.FocusFor(entry.Game!);
        var asked = await Ask();
        Assert.Equal(CoachPrompt.Build(entry.Game!, "John", usual: entry.Vs, focus: focus, call: entry.Call), asked);
        Assert.Equal("missed_shots", Json(asked.Item2).GetProperty("focus").GetProperty("stat").GetString());

        // the stored call and comparison win over anything worked out again
        (entry.Call, entry.Vs) = (new(CallKind.TeammateIdle, Teammate: 48), entry.Vs! with { UsualCount = 77 });
        var json = Json((await Ask()).Item2);
        Assert.Equal((48, 77), (json.GetProperty("teammate_idle_seconds").GetDouble(), json.GetProperty("usual_games").GetInt32()));
    }

    [Fact]
    public async Task Without_a_stat_to_name_the_strip_only_calls_a_usual_night_usual()
    {
        async Task<string> Line(params RocketLeagueMetrics[] games) { var n = await Play(games); n.Vm.GameRunning = false; return n.Vm.SummaryLine; }
        Assert.Equal("Tonight looked like your usual games. Nothing stands out.", await Line(T(10, true)));
        Assert.Equal("Nothing stands out.", await Line(T(10, true, dc: 4))); // worse than usual, not enough to fix
        Assert.Equal("Nothing stands out.", await Line(T(10, false, mateMinutes: 1)));
    }

    [Fact]
    public async Task A_fix_without_a_usual_to_compare_with_still_names_its_stat()
    {
        var history = GameHistory.InMemory();
        var game = T(10, false, dc: 2, missed: 6, shots: 2);
        var vm = new MainViewModel(new Settings()) { History = history, Clock = () => Now, GameStartedAt = () => Now.AddMinutes(-41), Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game) };
        vm.GameRunning = true;
        await vm.OnReplaySaved(game.File);
        vm.GameRunning = false;
        Assert.Equal("Missed shots in tonight's losses: 6 a game.", vm.SummaryLine);
    }

    [Fact]
    public async Task A_summary_with_nothing_to_fix_hides_the_next_game_strip_for_45_minutes()
    {
        var n = await Play(T(10, true, missed: 0));
        n.Vm.GameRunning = false;
        Assert.True(n.Vm.HeroSession && n.Vm.HeroSpeaks);
        Assert.False(n.Vm.ShowsFix);
        Assert.False(NamesAFix(n.Vm));

        n.Clock = Now + MainViewModel.TakeHold;
        n.Vm.Refresh();
        Assert.True(NamesAFix(n.Vm));
    }

    [Fact]
    public async Task Without_an_ai_nothing_is_hidden()
    {
        var n = await Play(T(10, true, missed: 0));
        n.Vm.Settings = new Settings();
        n.Vm.Latest!.TakeState = TakeState.NoKey;
        Assert.True(NamesAFix(n.Vm));
        n.Vm.GameRunning = false;
        Assert.Equal(TakeState.NoKey, n.Vm.SummaryState);
        Assert.True(NamesAFix(n.Vm));
    }

    [Fact]
    public async Task A_restored_session_keeps_its_text_asks_nobody_and_judges_the_same_way()
    {
        var n = await Play(T(30, false, dc: 9, missed: 0), T(20, false, dc: 9, missed: 0), T(10, false, dc: 20, mateMinutes: 1));
        n.Vm.GameRunning = false;
        var asked = 0;
        var again = new MainViewModel(n.Vm.Settings)
        {
            History = n.Vm.History, Debriefs = n.Vm.Debriefs, Clock = () => Now,
            AskCoach = (_, _, _) => { asked++; return Task.FromResult(""); }, AskSession = (_, _, _) => { asked++; return Task.FromResult(""); },
        };
        again.Refresh();
        again.Restore();

        Assert.True(again.Restored);
        Assert.Equal(0, asked);
        Assert.Equal("Summary.", again.SummaryTake);
        Assert.Equal(n.Vm.SummaryLine, again.SummaryLine);
        Assert.Equal(("double_commits", 1), (again.Summary!.Fix!.Stat.Key, again.Summary.TeammateLosses));
        Assert.Equal(n.Vm.Replays.Select(r => (r.Verdict, r.VerdictMark)), again.Replays.Select(r => (r.Verdict, r.VerdictMark)));
    }
}
