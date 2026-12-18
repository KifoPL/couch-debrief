using System.Text.Json;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.DashboardFixture;

namespace CouchDebrief.Tests;

/// <summary>1v1 and 3v3 next to 2v2 (issue #9): every teammate counts, 1v1 has none, and each mode is its own baseline.</summary>
public class ModesTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    static FakeReplay ThreeVsThree() => new FakeReplay(3).Player(1, "me", 0).Player(2, "first", 0).Player(3, "second", 0)
        .Player(4, "o1", 1).Player(5, "o2", 1).Player(6, "o3", 1);

    static RocketLeagueMetrics TwoAheadOneBack() => ReplayAnalyzer.Analyze(ThreeVsThree()
        .Ball(0, -1000, z: 17).Car(1, 0, 0).Car(2, 0, 500).Car(3, 0, -4800).Car(4, 0, 4000).Car(5, 500, 4000).Car(6, -500, 4000).Frame(0, delta: 0)
        .Ball(0, -1100, z: 17).Frame(0.1).Frame(0.2).Build(), "c", FakeReplay.Me)!;

    static RocketLeagueMetrics Solo() => ReplayAnalyzer.Analyze(new FakeReplay(1).Player(1, "me", 0).Player(2, "opp", 1)
        .Ball(0, -3000, z: 17).Car(1, 0, -4500).Car(2, 0, 3000).Frame(0, delta: 0)
        .Car(1, -300, -3000, vx: 500).Frame(0.1).Frame(0.2).Goal(1).Frame(0.3).Build(), "d", FakeReplay.Me)!;

    static IReadOnlyDictionary<string, double> Me(RocketLeagueMetrics g) => g.Players["me"];

    // ---- M2: the analyzer in 3v3 ----

    [Fact]
    public void A_double_commit_with_the_second_teammate_counts()
    {
        // I and my SECOND teammate both go flat out for a ball in our defensive third and it gets hit; the first teammate is up field.
        var replay = ThreeVsThree()
            .Ball(0, -3000, z: 17).Car(1, 0, -4500).Car(2, 0, 2000).Car(3, 1000, -4500).Car(4, 0, 4000).Car(5, 500, 4000).Car(6, -500, 4000).Frame(0, delta: 0)
            .Car(1, -300, -3000, vx: 1200).Car(3, 300, -3000, vx: -1200).Frame(0.1)
            .Ball(0, -3000, z: 17, vy: 2000).Frame(0.2).Frame(0.3).Build();

        var me = Me(ReplayAnalyzer.Analyze(replay, "a", FakeReplay.Me)!);

        Assert.Equal(1, me["double_commits"]);
        Assert.Equal(1, me["dc_strict"]);
        Assert.Equal(1, me["dc_def"]);
        Assert.Equal(0, me["pct_last_man"]); // the first teammate is behind me at the start, the second level with me
    }

    [Fact]
    public void The_middle_player_is_not_last_man_and_not_last_back_on_a_conceded_goal()
    {
        // second teammate in goal, me in the middle, first teammate forward; then the other team scores
        var replay = ThreeVsThree()
            .Ball(0, 1000, z: 17).Car(1, 0, -2000).Car(2, 0, 0).Car(3, 0, -4800).Car(4, 0, 4000).Car(5, 500, 4000).Car(6, -500, 4000).Frame(0, delta: 0)
            .Ball(0, 1100, z: 17).Frame(0.1).Frame(0.2).Frame(0.3).Goal(1).Frame(0.4).Build();

        var game = ReplayAnalyzer.Analyze(replay, "b", FakeReplay.Me)!;

        Assert.Equal(0, Me(game)["pct_last_man"]);
        var goal = Assert.Single(game.Conceded);
        Assert.False(goal.LastBack);
        Assert.Equal(-4800, goal.MateY); // the deepest teammate
    }

    [Fact]
    public void Two_ahead_and_one_back_is_not_the_whole_team_ahead()
    {
        var me = Me(TwoAheadOneBack());

        Assert.Equal(0, me["pct_both_ahead"]);
        Assert.Equal(0, me["pct_last_man"]);
        Assert.Equal(100, me["pct_ahead_of_ball"]);
    }

    [Fact]
    public void A_1v1_replay_has_no_teammate_numbers_and_the_card_never_shows_them()
    {
        var game = Solo();

        Assert.Equal(1, game.TeamSize);
        Assert.Equal(0, Me(game)["double_commits"]);
        Assert.False(Assert.Single(game.Conceded).LastBack); // no teammate, so never "last back" (nobody to be behind)
        Assert.DoesNotContain("double commit", GameNotes.Details(game));
        Assert.DoesNotContain("last back", GameNotes.Details(game));
    }

    // ---- M3: 1v1 hides every teammate metric ----

    static readonly string[] TeammateWords = ["double commit", "last man", "last back", "teammate", "both ahead", "mate"];

    [Fact]
    public void In_1v1_the_dashboard_baseline_card_and_prompt_leave_out_teammate_stats()
    {
        var games = MixedHistory(Now).Games(1);
        Assert.Equal(7, games.Count);

        var stats = Dashboard.Build(games, [], DashboardPeriod.All, Now);
        Assert.NotEmpty(stats.WinsVsLosses);
        Assert.DoesNotContain(stats.WinsVsLosses, s => ReplaySet.TeammateKeys.Contains(s.Key));

        var game = games[^1];
        var vs = Baseline.Compare(game, games);
        Assert.NotEmpty(vs.Stats);
        Assert.DoesNotContain(vs.Stats, s => ReplaySet.TeammateKeys.Contains(s.Key));

        Assert.Equal("2 shot attempts, 0 on target · 3 saves", GameNotes.Details(Game(Now, true, shots: 0, missed: 2, saves: 3, teamSize: 1)));
        var details = GameNotes.Details(game);
        Assert.DoesNotContain(TeammateWords, w => details.Contains(w, StringComparison.OrdinalIgnoreCase));

        var prompt = JsonDocument.Parse(CoachPrompt.Build(game, "John", usual: vs).User).RootElement;
        var keys = prompt.EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain(keys, k => ReplaySet.TeammateKeys.Contains(k) || ReplaySet.TeammateKeys.Contains(k.Replace("usual_", "")));
        Assert.DoesNotContain("teammate_left_early", keys);
        Assert.Equal("1v1", prompt.GetProperty("mode").GetString());
    }

    [Fact]
    public void A_2v2_prompt_has_no_mode_and_still_has_the_teammate_fields()
    {
        var game = Game(Now, false, dc: 6);
        var prompt = JsonDocument.Parse(CoachPrompt.Build(game, "John").User).RootElement;
        Assert.False(prompt.TryGetProperty("mode", out _));
        Assert.True(prompt.TryGetProperty("double_commits", out _));
        Assert.True(prompt.TryGetProperty("teammate_left_early", out _));
        Assert.Equal("Loss 1–3 · 5:00", GameNotes.Headline(game));
    }

    [Fact]
    public void A_3v3_card_and_prompt_name_the_mode()
    {
        var game = Game(Now, true, dc: 9, teamSize: 3);
        Assert.Equal("Win 3–1 · 5:00 · 3v3", GameNotes.Headline(game));
        Assert.Equal("1v1", GameNotes.Headline(Game(Now, true, teamSize: 1))[^3..]);
        var prompt = JsonDocument.Parse(CoachPrompt.Build(game, "John").User).RootElement;
        Assert.Equal("3v3", prompt.GetProperty("mode").GetString());
        Assert.Equal(9, prompt.GetProperty("double_commits").GetDouble());
    }

    // ---- M4: each game against its own mode ----

    [Fact]
    public void A_3v3_game_is_measured_only_against_3v3_games()
    {
        var history = MixedHistory(Now).AllGames();
        var loss = Game(Now, false, dc: 12, missed: 2, teamSize: 3);

        var vs = Baseline.Compare(loss, [.. history, loss]);

        var losses3 = history.Where(g => g.TeamSize == 3 && g.Result == "L").ToList();
        Assert.Equal(losses3.Count, vs.UsualCount);
        Assert.Equal(losses3.Average(g => g.Players["me"]["double_commits"]), vs.Stats.Single(s => s.Key == "double_commits").Usual);
        Assert.StartsWith("Worse than your usual 3v3 loss: double commits 12", Baseline.Verdict(vs));
    }

    [Fact]
    public void A_first_1v1_win_sets_the_bar_even_after_many_2v2_wins()
    {
        var history = History(Now).AllGames();
        var win = Game(Now, true, shots: 7, goals: 4, teamSize: 1);

        Assert.Equal("Your first 1v1 win on record. It sets the bar.", Baseline.Verdict(Baseline.Compare(win, [.. history, win])));
        Assert.Equal("Your first win on record. It sets the bar.", Baseline.Verdict(Baseline.Compare(Game(Now, true), []))); // 2v2 reads as before
    }

    [Fact]
    public void A_mixed_night_counts_every_game_and_compares_the_mode_played_most()
    {
        var history = MixedHistory(Now).AllGames();
        Assert.Equal([2, 3, 1], ReplaySet.Modes(history)); // most played first
        RocketLeagueMetrics[] tonight =
            [Game(Now.AddMinutes(-30), false, dc: 9, teamSize: 3), Game(Now.AddMinutes(-20), true, teamSize: 1), Game(Now.AddMinutes(-10), true, dc: 5, teamSize: 3)];

        var s = Baseline.Session(tonight, [.. history, .. tonight], TimeSpan.FromMinutes(30));

        Assert.Equal((2, 1), (s.Wins, s.Losses));
        Assert.Equal(history.Count(g => g.TeamSize == 3 && g.Result == "W"), s.InWins!.UsualCount); // 3v3 wins only, the 1v1 win left out
        Assert.Equal(5, s.InWins.Stats.Single(x => x.Key == "double_commits").This);
    }

    // ---- Which games count ----

    [Fact]
    public void History_hands_out_one_mode_at_a_time_and_a_replay_without_a_team_size_stays_out_as_before()
    {
        var h = MixedHistory(Now);
        var unknown = Game(Now.AddDays(-1), true) with { File = "unknown.replay", TeamSize = null };
        h.Add(unknown, Now.ToUniversalTime());

        Assert.Equal(18, h.Games().Count);
        Assert.Equal(18, h.Games(2).Count);
        Assert.Equal(9, h.Games(3).Count);
        Assert.Equal(7, h.Games(1).Count);
        Assert.Equal(34, h.AllGames().Count);
        Assert.DoesNotContain(h.AllGames(), g => g.File == "unknown.replay");
    }

    [Fact]
    public void Lobby_averages_name_the_whole_team_in_3v3_and_drop_teammate_stats_in_1v1()
    {
        var three = TwoAheadOneBack();
        var two = ReplayAnalyzer.Analyze(new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Player(3, "o1", 1).Player(4, "o2", 1)
            .Ball(0, -1000, z: 17).Car(1, 0, 0).Car(2, 0, 500).Car(3, 0, 4000).Car(4, 500, 4000).Frame(0, delta: 0)
            .Ball(0, -1100, z: 17).Frame(0.1).Frame(0.2).Build(), "e", FakeReplay.Me)!;
        var one = Solo();

        Assert.Equal("% whole team ahead", ReplaySet.Summarize([three]).Averages.Single(m => m.Key == "pct_both_ahead").Label);
        Assert.Equal("% both ahead of ball", ReplaySet.Summarize([two]).Averages.Single(m => m.Key == "pct_both_ahead").Label);
        Assert.DoesNotContain(ReplaySet.Summarize([one]).Averages, m => ReplaySet.TeammateKeys.Contains(m.Key));
    }

    // ---- John's line across modes ----

    /// <summary>Six 2v2 games ten days ago and whatever else is passed, saved as played.</summary>
    static GameHistory TwoVsTwoLongAgo(params RocketLeagueMetrics[] more)
    {
        var h = GameHistory.InMemory();
        for (var i = 0; i < 6; i++)
        {
            var at = Now.AddDays(-10).AddMinutes(i * 7);
            h.Add(Game(at, i % 2 == 0), at.ToUniversalTime());
        }
        foreach (var g in more) h.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        return h;
    }

    [Fact]
    public void A_1v1_played_today_means_no_days_off_on_the_2v2_pill()
    {
        var vm = new MainViewModel(new Settings()) { History = TwoVsTwoLongAgo(Game(Now.AddHours(-1), true, teamSize: 1)), Clock = () => Now };
        vm.Refresh();
        Assert.Equal(1, vm.Mode);

        vm.PickModeCommand.Execute(2);

        Assert.Equal(2, vm.Mode);
        Assert.NotEqual("0 min", vm.Today);
        Assert.DoesNotContain("days off", vm.Coach);
    }

    [Fact]
    public void With_few_games_in_a_mode_John_names_it_but_a_2v2_only_player_hears_todays_line()
    {
        var few = TwoVsTwoLongAgo(Game(Now.AddDays(-1), true, teamSize: 1));
        var vm = new MainViewModel(new Settings()) { History = few, Clock = () => Now };
        vm.Refresh();
        Assert.Equal(1, vm.Mode);
        Assert.Equal("Only one 1v1 game in. Save a few more and I'll start judging your 1v1 properly.", vm.Coach);

        var only2 = GameHistory.InMemory();
        only2.Add(Game(Now.AddDays(-1), true), Now.ToUniversalTime());
        var today = new MainViewModel(new Settings()) { History = only2, Clock = () => Now };
        today.Refresh();
        Assert.False(today.ShowModePills);
        Assert.Equal("Only 1 game in. Save a few more and I'll start judging properly.", today.Coach); // exactly as before

        Assert.Equal("Only three 3v3 games in. Save a few more and I'll start judging your 3v3 properly.",
            CoachLine.For([.. Enumerable.Range(1, 3).Select(i => Game(Now.AddDays(-i), true, teamSize: 3))], [], Dashboard.Build([], [], DashboardPeriod.All, Now), false, Now, "3v3").Text);
    }

    [Fact]
    public void A_restored_session_keeps_its_3v3_and_1v1_games()
    {
        // The app restarts after a mixed evening: every game of the last session comes back, not only the 2v2 ones.
        var history = GameHistory.InMemory();
        var night = new[] { Game(Now.AddMinutes(-40), true, teamSize: 3), Game(Now.AddMinutes(-30), false, teamSize: 1), Game(Now.AddMinutes(-20), true) };
        foreach (var g in night) history.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
        var debriefs = new InMemoryDebriefStore();
        debriefs.Save(new SessionDebrief(Now.AddMinutes(-45), Now.AddMinutes(-10), [.. night.Select(g => g.File)], 2, 1, "Two wins, one loss."));
        var vm = new MainViewModel(new Settings()) { History = history, Debriefs = debriefs, Clock = () => Now };

        vm.Restore();

        Assert.True(vm.Restored);
        Assert.Equal(night.Select(g => g.File).Order(), vm.Replays.Select(r => r.Game!.File).Order());
    }
}
