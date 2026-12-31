using System.Text.Json;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The four games of one evening that were praised for a zero that said nothing, over a history with the same usual numbers.</summary>
static class ReportedGames
{
    static readonly DateTime Day = new(2026, 12, 28);

    /// <param name="attempts">Shots taken; the ones that didn't miss were on target.</param>
    public static RocketLeagueMetrics Make(DateTime saved, bool win, string score, int length, double dc, double behind, double missed, double attempts, double zeroBoost)
    {
        var at = saved.AddSeconds(-length);
        return new()
        {
            File = $"{at:yyyyMMddHHmmss}.replay", Date = at.ToString("yyyy-MM-dd HH-mm-ss"), Map = "Stadium_P", Me = "me",
            Result = win ? "W" : "L", Score = score, LengthSeconds = length, TeamSize = 2, MyTeam = 0, Conceded = [],
            Players = new Dictionary<string, IReadOnlyDictionary<string, double>>
            {
                ["me"] = new Dictionary<string, double>
                {
                    ["team"] = 0, ["minutes"] = length / 60.0, ["goals"] = win ? 2 : 1, ["shots"] = attempts - missed, ["saves"] = 1,
                    ["shot_attempts"] = attempts, ["missed_shots"] = missed, ["double_commits"] = dc, ["dc_behind"] = behind, ["pct_zero_boost"] = zeroBoost,
                },
                ["mate"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = length / 60.0 },
                [$"opp-{at:MMddHHmmss}"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = length / 60.0 },
            },
        };
    }

    /// <summary>Twenty wins (2.2 / 0.2 / 0.4) and twenty losses (2.2 / 0.7 / 1.6): double commits, those while behind, missed shots.
    /// The report didn't give the usual time on zero boost; 16% and 13% keep it about usual in every game.</summary>
    public static readonly RocketLeagueMetrics[] Past = [.. Enumerable.Range(0, 40).Select(i =>
    {
        var (win, n) = (i % 2 == 0, i / 2);
        return Make(Day.AddDays(-1 - i / 4).AddHours(17 + i % 4 * 0.3), win, win ? "3-1" : "1-3", 330, n < 4 ? 3 : 2,
            win ? (n < 4 ? 1 : 0) : (n < 14 ? 1 : 0), win ? (n < 8 ? 1 : 0) : (n < 12 ? 2 : 1), win ? 4 : 5, win ? 16 : 13);
    })];

    public static readonly RocketLeagueMetrics[] Tonight =
    [
        Make(Day.AddHours(17).AddMinutes(44), true, "7-1", 209, 2, 0, 1, 3, 14.3),
        Make(Day.AddHours(17).AddMinutes(54), true, "3-0", 126, 2, 0, 0, 3, 18.0),
        Make(Day.AddHours(17).AddMinutes(55), true, "3-0", 309, 2, 0, 1, 6, 18.3),
        Make(Day.AddHours(18).AddMinutes(4), false, "5-6", 339, 2, 0, 0, 5, 12.5),
    ];

    /// <summary>The app after the four games were saved one by one, Rocket League still open. The coach's words are filler.</summary>
    public static async Task<MainViewModel> Played()
    {
        const string take = "The coach's words go here, about as long as this.";
        var clock = Day.AddHours(17.6);
        var history = GameHistory.InMemory();
        foreach (var g in Past) history.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        var vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, Clock = () => clock, PlaySessions = [new(clock, Day.AddHours(18).AddMinutes(5))],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Tonight.Single(g => g.File == path)),
            AskCoach = (_, _, _) => Task.FromResult(take), AskSession = (_, _, _) => Task.FromResult(take),
        };
        vm.GameRunning = true;
        foreach (var g in Tonight)
        {
            clock = Dashboard.PlayedAt(g)!.Value.AddSeconds(g.LengthSeconds);
            await vm.OnReplaySaved(g.File);
        }
        clock = Day.AddHours(18).AddMinutes(5);
        vm.Refresh();
        return vm;
    }
}

/// <summary>Praise only for what really stood out: never a zero the player always has, never double commits while behind.</summary>
public class ZeroPraiseTests
{
    static readonly DateTime Now = new(2026, 12, 28, 19, 0, 0);

    static JsonElement Json(string user) => JsonDocument.Parse(user).RootElement;
    static string? WentWell(string user) => Json(user).TryGetProperty("went_well", out var w) ? w.GetString() : null;
    static StatVsUsual Stat(string key, double now, double usual) =>
        Baseline.Stats.Where(s => s.Key == key).Select(s => new StatVsUsual(s.Key, s.Label, now, usual, s.LowerIsBetter, s.Percent)).Single();

    /// <summary>Regression: three of these were praised for double commits while behind, 0 against a usual 0.2 or 0.7.</summary>
    [Theory]
    [InlineData(0, "≈ Usual", "About your usual win. Nothing stands out.", null)]
    [InlineData(1, "↑ Better", "Better than your usual win: 3 of 3 shots on target.", "missed_shots")]
    [InlineData(2, "≈ Usual", "About your usual win. Nothing stands out.", null)]
    [InlineData(3, "↑ Better", "Better than your usual loss: 5 of 5 shots on target.", "missed_shots")]
    public void The_reported_games_are_praised_only_for_what_stood_out(int index, string mark, string line, string? wentWell)
    {
        var game = ReportedGames.Tonight[index];
        var vs = Baseline.Compare(game, ReportedGames.Past);
        var call = GameCall.For(game, vs);
        var user = CoachPrompt.Build(game, "John", usual: vs, call: call).User;
        Assert.Equal((mark, line, wentWell, wentWell), (call.Mark(vs), call.Line(vs), call.Stat?.Key, WentWell(user)));
        Assert.DoesNotContain("dc_behind", user);
    }

    [Fact]
    public async Task The_reported_evening_reads_the_same_on_the_cards_the_strip_and_in_the_prompt()
    {
        var vm = await ReportedGames.Played();
        Assert.Equal(["↑ Better", "≈ Usual", "↑ Better", "≈ Usual"], vm.Replays.Select(r => r.VerdictMark)); // newest first
        Assert.Equal([true, false, true, false], vm.Replays.Select(r => r.VerdictBetter));
        vm.GameRunning = false;
        Assert.Equal("Shots on target in tonight's losses: 5 of 5.", vm.SummaryLine);
        var user = CoachPrompt.BuildSession(vm.Summary!, "John").User;
        Assert.Equal("missed_shots", Json(user).GetProperty("went_well").GetProperty("stat").GetString());
        Assert.DoesNotContain("dc_behind", user);
    }

    [Theory]
    [InlineData("double_commits", 1, 1.9, false)]
    [InlineData("double_commits", 1, 2, true)]
    [InlineData("missed_shots", 0, 0.9, false)]
    [InlineData("missed_shots", 0, 1, true)]
    [InlineData("missed_shots", 7 / 3.0 - 1, 7 / 3.0, true)] // averages: exactly one fewer, whatever the rounding
    [InlineData("dc_behind", 0, 5, false)]
    [InlineData("pct_zero_boost", 14, 18, true)] // a percentage keeps the 15% rule
    [InlineData("pct_zero_boost", 16, 18, false)]
    public void A_count_is_praise_only_from_one_whole_time_fewer(string key, double now, double usual, bool praise)
    {
        foreach (var win in new[] { true, false })
        {
            var vs = new GameVsUsual(win, 20, [Stat(key, now, usual)]);
            var call = GameCall.For(ReportedGames.Make(Now, win, "1-1", 300, 0, 0, 0, 0, 10), vs);
            Assert.Equal(praise ? key : null, call.Stat?.Key);
            Assert.Equal(praise ? "↑ Better" : "≈ Usual", call.Mark(vs));
            Assert.Equal(praise ? key : null, vs.Standout?.Key);
            Assert.Equal(praise ? key : null, new SessionVsUsual(1, 0, TimeSpan.Zero, vs, null).WentWell?.Stat.Key);
        }
    }

    [Theory]
    [InlineData(2, 0.4, false)] // two on target is luck
    [InlineData(3, 0.4, true)]
    [InlineData(3, 0, false)] // a player who never misses
    public void Every_shot_on_target_is_praise_from_three_shots(int shots, double usualMissed, bool praise)
    {
        var past = Enumerable.Range(1, 5).Select(i => ReportedGames.Make(Now.AddDays(-i), true, "3-1", 300, 0, 0, i <= usualMissed * 5 ? 1 : 0, 4, 10)).ToList();
        var games = Enumerable.Range(0, 2).Select(i => ReportedGames.Make(Now.AddMinutes(i * 10), true, "3-1", 300, 0, 0, 0, shots, 10)).ToList();
        var vs = Baseline.Compare(games[0], past);
        Assert.Equal(praise ? $"Better than your usual win: {shots} of {shots} shots on target." : "About your usual win. Nothing stands out.", GameCall.For(games[0], vs).Line(vs));
        Assert.Equal(praise ? "missed_shots" : null, Baseline.Session(games, past, TimeSpan.FromMinutes(20)).WentWell?.Stat.Key);
    }

    [Fact]
    public void Double_commits_while_behind_can_still_be_the_fix_and_then_both_prompts_carry_them()
    {
        var game = ReportedGames.Make(Now, true, "3-2", 300, 3, 3, 1, 4, 16);
        var vs = Baseline.Compare(game, ReportedGames.Past);
        var call = GameCall.For(game, vs);
        Assert.Equal((CallKind.Fix, "dc_behind"), (call.Kind, call.Stat!.Key));
        var json = Json(CoachPrompt.Build(game, "John", usual: vs, call: call).User);
        Assert.Equal((3, 0.2), (json.GetProperty("dc_behind").GetDouble(), json.GetProperty("usual_dc_behind").GetDouble()));

        var session = Baseline.Session([game], ReportedGames.Past, TimeSpan.FromMinutes(6));
        Assert.Equal("dc_behind", session.Fix!.Stat.Key);
        json = Json(CoachPrompt.BuildSession(session, "John").User).GetProperty("tonights_wins");
        Assert.Equal((3, 0.2), (json.GetProperty("dc_behind").GetDouble(), json.GetProperty("usual_dc_behind").GetDouble()));
    }

    [Fact]
    public void In_any_game_the_pill_the_line_and_the_prompt_praise_the_same_stat_and_never_double_commits_while_behind()
    {
        foreach (var win in new[] { true, false })
            foreach (var past in new[] { [], ReportedGames.Past })
                for (var dc = 0; dc < 7; dc++)
                    for (var behind = 0; behind <= dc; behind++)
                        for (var missed = 0; missed < 5; missed++)
                            foreach (var zero in new[] { 5, 15, 30 })
                            {
                                var game = ReportedGames.Make(Now, win, "3-2", 300, dc, behind, missed, 6, zero);
                                var vs = Baseline.Compare(game, past);
                                var call = GameCall.For(game, vs);
                                var user = CoachPrompt.Build(game, "John", usual: vs, call: call).User;
                                var at = $"{win} {past.Length} {dc} {behind} {missed} {zero}";

                                var fixesBehind = call is { Kind: CallKind.Fix, Stat.Key: "dc_behind" };
                                Assert.True(fixesBehind == user.Contains("dc_behind"), at);
                                Assert.False(call is { NothingToFix: true, Stat.Key: "dc_behind" }, at);
                                Assert.False(vs.Standout is { Key: "dc_behind", Worse: false }, at);
                                Assert.True(call.Mark(vs) == "↑ Better" == (WentWell(user) is not null), at);
                                if (WentWell(user) is { } key)
                                {
                                    Assert.Equal(call.Stat!.Key, key);
                                    Assert.Contains(key == "missed_shots" && missed == 0 ? "6 of 6 shots on target" : call.Stat.Label, call.Line(vs), StringComparison.OrdinalIgnoreCase);
                                }

                                var session = Baseline.Session([game], past, TimeSpan.FromMinutes(6));
                                Assert.False(session.WentWell?.Stat.Key == "dc_behind", at);
                                Assert.True(session.Fix?.Stat.Key == "dc_behind" == CoachPrompt.BuildSession(session, "John").User.Contains("dc_behind"), at);
                            }
    }
}
