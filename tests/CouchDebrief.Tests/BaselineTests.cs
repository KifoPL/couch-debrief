using System.Text.Json;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Your own baseline: wins against your wins, losses against your losses, and what counts as better or worse.</summary>
public class BaselineTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    static RocketLeagueMetrics Game(int minutesAgo, bool win, double dc = 4, double missed = 2) =>
        DashboardFixture.Game(Now.AddMinutes(-minutesAgo), win, dc: dc, missed: missed);

    /// <summary>Two wins (3 and 5 double commits) and three losses (6, 6 and 9), on other days.</summary>
    static readonly RocketLeagueMetrics[] Before =
    [
        Game(3000, true, dc: 3), Game(3100, true, dc: 5),
        Game(3200, false, dc: 6), Game(3300, false, dc: 6), Game(3400, false, dc: 9),
    ];

    static double Usual(GameVsUsual vs, string key) => vs.Stats.Single(s => s.Key == key).Usual!.Value;

    [Fact]
    public void A_loss_is_measured_only_against_earlier_losses_and_never_against_itself()
    {
        var loss = Game(5, false, dc: 4);
        var vs = Baseline.Compare(loss, [.. Before, loss]);

        Assert.False(vs.Win);
        Assert.Equal(3, vs.UsualCount);
        Assert.Equal(7, Usual(vs, "double_commits")); // (6 + 6 + 9) / 3, the 4 of this game left out
    }

    [Fact]
    public void A_win_is_measured_only_against_earlier_wins()
    {
        var win = Game(5, true, dc: 8);
        var vs = Baseline.Compare(win, [.. Before, win]);

        Assert.True(vs.Win);
        Assert.Equal(2, vs.UsualCount);
        Assert.Equal(4, Usual(vs, "double_commits"));
    }

    [Theory]
    [InlineData(8.4, true, false)] // 1.6 under 10 is 16%: better
    [InlineData(8.6, false, false)] // 14%: about usual
    [InlineData(11.7, false, false)] // 1.7 of 11.7 is 14.5%: about usual
    [InlineData(11.8, false, true)] // 1.8 of 11.8 is 15.3%: worse
    public void Fifteen_percent_of_the_bigger_value_is_the_line(double now, bool better, bool worse)
    {
        var s = new StatVsUsual("double_commits", "Double commits", now, 10, LowerIsBetter: true, Percent: false);
        Assert.Equal(better, s.Better);
        Assert.Equal(worse, s.Worse);
    }

    [Fact]
    public void The_standout_is_the_stat_furthest_from_usual_and_the_verdict_names_it_with_both_numbers()
    {
        var loss = Game(5, false, dc: 7, missed: 6); // double commits on usual, missed shots three times usual
        var vs = Baseline.Compare(loss, [.. Before, loss]);

        Assert.Equal("missed_shots", vs.Standout!.Key);
        Assert.True(vs.Standout.Worse);
        Assert.Equal("Worse than your usual loss: missed shots 6, you average 2.", Baseline.Verdict(vs));
    }

    [Fact]
    public void Nothing_far_enough_from_usual_reads_as_about_usual()
    {
        var loss = Game(5, false, dc: 7);
        var vs = Baseline.Compare(loss, [.. Before, loss]);

        Assert.Null(vs.Standout);
        Assert.Equal("About your usual loss. Nothing stands out.", Baseline.Verdict(vs));
    }

    [Fact]
    public void The_first_win_on_record_sets_the_bar()
    {
        var losses = Before.Where(g => g.Result == "L").ToArray();
        var win = Game(5, true);
        var vs = Baseline.Compare(win, [.. losses, win]);

        Assert.True(vs.FirstOfKind);
        Assert.Null(vs.Standout);
        Assert.All(vs.Stats, s => Assert.Null(s.Usual));
        Assert.Equal("Your first win on record. It sets the bar.", Baseline.Verdict(vs));
        Assert.Equal("Your first loss on record. It sets the bar.", Baseline.Verdict(Baseline.Compare(Game(5, false), [.. Before.Where(g => g.Result == "W")])));
    }

    [Fact]
    public void A_session_puts_tonights_wins_against_the_usual_win_and_tonights_losses_against_the_usual_loss()
    {
        RocketLeagueMetrics[] tonight = [Game(30, false, dc: 4), Game(20, true, dc: 6), Game(10, false, dc: 8)];
        var s = Baseline.Session(tonight, [.. Before, .. tonight], TimeSpan.FromMinutes(41));

        Assert.Equal((1, 2, 3), (s.Wins, s.Losses, s.Games));
        Assert.Equal(6, s.InWins!.Stats.Single(x => x.Key == "double_commits").This);
        Assert.Equal(4, Usual(s.InWins, "double_commits"));
        Assert.Equal(6, s.InLosses!.Stats.Single(x => x.Key == "double_commits").This); // (4 + 8) / 2
        Assert.Equal(7, Usual(s.InLosses, "double_commits"));
        Assert.Equal(3, s.InLosses.UsualCount); // tonight's own losses are not their own baseline
    }

    [Fact]
    public void A_session_with_no_wins_has_no_wins_group()
    {
        var s = Baseline.Session([Game(10, false)], Before, TimeSpan.FromMinutes(6));
        Assert.Null(s.InWins);
        Assert.NotNull(s.InLosses);
    }

    /// <summary>B7: what goes in the store is plain data, so issue #4 can write it to disk as JSON unchanged.</summary>
    [Fact]
    public void Debriefs_are_plain_data_that_round_trip_through_json()
    {
        var game = new GameDebrief("20261217202400L.replay", Now, "L", "Six missed shots.");
        var session = new SessionDebrief(Now.AddMinutes(-41), Now, ["a.replay", "b.replay"], 1, 2, "One win, two losses.");

        Assert.Equal(game, JsonSerializer.Deserialize<GameDebrief>(JsonSerializer.Serialize(game)));
        var back = JsonSerializer.Deserialize<SessionDebrief>(JsonSerializer.Serialize(session))!;
        Assert.Equal(session with { Files = [] }, back with { Files = [] });
        Assert.Equal(session.Files, back.Files);
        foreach (var t in new[] { typeof(GameDebrief), typeof(SessionDebrief) })
            Assert.All(t.GetProperties().Where(p => p.Name != "EqualityContract"), p => Assert.True(
                p.PropertyType == typeof(string) || p.PropertyType == typeof(int) || p.PropertyType == typeof(DateTime)
                || p.PropertyType == typeof(IReadOnlyList<string>), $"{t.Name}.{p.Name} is {p.PropertyType.Name}"));
    }

    [Fact]
    public void The_in_memory_store_keeps_the_latest_take_per_game_and_one_entry_per_session()
    {
        var store = new InMemoryDebriefStore();
        store.Save(new GameDebrief("a.replay", Now, "W", null));
        store.Save(new GameDebrief("A.replay", Now, "W", "Clean win."));
        var start = Now.AddMinutes(-41);
        store.Save(new SessionDebrief(start, Now, ["a.replay"], 1, 0, null));
        store.Save(new SessionDebrief(start, Now, ["a.replay"], 1, 0, "One win."));

        Assert.Equal("Clean win.", store.Game("a.replay")!.Take);
        Assert.Equal("One win.", Assert.Single(store.Sessions()).Summary);
    }

    static string TempDebriefs() => Path.Combine(Path.GetTempPath(), "cd-debriefs", Guid.NewGuid().ToString("N"), "debriefs.json");

    /// <summary>H1: the file store gives back what it saved through a new instance, keyed per player; a corrupt file loads empty.</summary>
    [Fact]
    public void The_file_store_round_trips_per_player_and_survives_a_corrupt_file()
    {
        var path = TempDebriefs();
        var store = FileDebriefStore.Load("me", path);
        var game = new GameDebrief("a.replay", Now, "W", "Clean win.");
        var session = new SessionDebrief(Now.AddMinutes(-41), Now, ["a.replay"], 1, 0, "One win.");
        store.Save(game);
        store.Save(session);
        store.Save(session with { Summary = "One win, again." }); // same start: replaces

        var back = FileDebriefStore.Load("me", path);
        Assert.Equal(game, back.Game("A.REPLAY"));
        var s = Assert.Single(back.Sessions());
        Assert.Equal(("One win, again.", session.Start), (s.Summary, s.Start));
        Assert.Equal(session.Files, s.Files);

        Assert.Null(FileDebriefStore.Load("someone-else", path).Game("a.replay"));
        Assert.Empty(FileDebriefStore.Load("someone-else", path).Sessions());

        File.WriteAllText(path, "{ \"Version\": 1, \"Games\": [");
        Assert.Empty(FileDebriefStore.Load("me", path).Sessions());
        File.WriteAllText(path, "{ \"Version\": 1, \"PlayerId\": \"me\", \"Games\": null, \"Sessions\": null }");
        var nulls = FileDebriefStore.Load("me", path);
        Assert.Null(nulls.Game("a.replay"));
        Assert.Empty(nulls.Sessions());
        Assert.Empty(FileDebriefStore.Load("me", TempDebriefs()).Sessions()); // no file yet
    }

    /// <summary>H10: a new player pick empties the file and hands it to the new player.</summary>
    [Fact]
    public void Setting_another_player_clears_the_file_store()
    {
        var path = TempDebriefs();
        var store = FileDebriefStore.Load("me", path);
        store.Save(new GameDebrief("a.replay", Now, "W", "Clean win."));
        store.Save(new SessionDebrief(Now.AddMinutes(-41), Now, ["a.replay"], 1, 0, "One win."));
        store.SetPlayer("me"); // same player: kept
        Assert.NotNull(FileDebriefStore.Load("me", path).Game("a.replay"));

        store.SetPlayer("someone-else");
        Assert.Null(store.Game("a.replay"));
        var reloaded = FileDebriefStore.Load("someone-else", path);
        Assert.Null(reloaded.Game("a.replay"));
        Assert.Empty(reloaded.Sessions());
        Assert.Empty(FileDebriefStore.Load("me", path).Sessions());
    }

    static RocketLeagueMetrics Without(RocketLeagueMetrics g, params string[] keys) => g with
    {
        Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { [g.Me] = g.Players[g.Me].Where(p => !keys.Contains(p.Key)).ToDictionary() },
    };

    /// <summary>Older games lack some stats. Counted as 0 they pull the usual down, and every new game reads as worse.</summary>
    [Fact]
    public void The_tonight_card_and_the_spacing_note_leave_games_without_the_stat_out()
    {
        var now = AskFixture.Now;
        var past = Enumerable.Range(1, 12).Select(i => AskFixture.Game(now.AddDays(-1).AddMinutes(-10 * i), false, "0-2", dc: 4, cars: 20))
            .Select((g, i) => i < 6 ? g : Without(g, "double_commits", "dc_behind", Baseline.TeamDistance, Baseline.TeamAhead)).ToArray();
        var game = AskFixture.Game(now, false, "0-2", dc: 4, cars: 20);

        var session = Baseline.Session([game], past, TimeSpan.FromMinutes(5));
        var dc = session.InLosses!.Stats.Single(s => s.Key == "double_commits");
        Assert.Equal((4, false, 6), (dc.Usual, dc.Worse, dc.UsualGames)); // "your usual loss has 4", not 2
        Assert.Null(session.Fix);
        Assert.Null(Baseline.Compare(game, past).Team); // 20 cars apart is usual, also next to games that don't know

        var far = Baseline.Compare(AskFixture.Game(now, false, "0-2", dc: 4, cars: 40), past).Team!;
        Assert.Equal((Baseline.TeamDistance, 20), (far.Key, far.Usual));
    }

    [Fact]
    public void A_game_without_a_stat_is_neither_better_nor_perfect()
    {
        var now = AskFixture.Now;
        var past = Enumerable.Range(1, 6).Select(i => AskFixture.Game(now.AddHours(-i), true, "2-0", dc: 5, missed: 3)).ToArray();
        var vs = Baseline.Compare(Without(AskFixture.Game(now, true, "2-0", shots: 4), "double_commits", "missed_shots"), past);
        Assert.DoesNotContain(vs.Stats, s => s.Key is "double_commits" or "missed_shots");
        Assert.Null(vs.Standout);
    }
}
