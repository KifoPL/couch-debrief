using System.Text.Json;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

public class CoachPromptTests
{
    static readonly DateTime At = new(2026, 12, 17, 20, 24, 0);

    [Fact]
    public void Prompt_names_the_coach_and_carries_the_games_numbers()
    {
        var game = DashboardFixture.Game(At, win: false, dc: 4, mateMinutes: 1.2);
        var (system, user) = CoachPrompt.Build(game, "Agnes");

        Assert.Contains("You are Agnes Debrief", system);
        Assert.Contains("under 220 characters", system);
        Assert.EndsWith(CoachPrompt.Manner(CoachId.John, CoachPrompt.Moment.Plain), system); // the teammate left: nothing to correct
        Assert.EndsWith(CoachPrompt.Manner(CoachId.John, CoachPrompt.Moment.Fix), CoachPrompt.Build(DashboardFixture.Game(At, win: false, dc: 4), "Agnes").System);

        using var stats = JsonDocument.Parse(user);
        Assert.Equal("loss", stats.RootElement.GetProperty("result").GetString());
        Assert.Equal("1-3", stats.RootElement.GetProperty("score").GetString());
        Assert.Equal("5:00", stats.RootElement.GetProperty("length").GetString());
        Assert.Equal(2, stats.RootElement.GetProperty("shots").GetDouble());
        Assert.False(stats.RootElement.TryGetProperty("double_commits", out _)); // no usual to call four fine, so nothing to bring up
        Assert.True(stats.RootElement.GetProperty("teammate_left_early").GetBoolean());
    }

    [Theory]
    [InlineData(6, CoachPrompt.Moment.Fix)] // a win with something to fix
    [InlineData(3, CoachPrompt.Moment.Plain)] // and one without
    public void Only_who_speaks_and_how_depends_on_the_coach(double dc, CoachPrompt.Moment moment)
    {
        // Every coach shares the rules and the numbers; only the first line and the last block change.
        var game = DashboardFixture.Game(At, win: true, dc: dc);
        string Rules(string system, CoachId coach)
        {
            Assert.EndsWith("\n\n" + CoachPrompt.Manner(coach, moment), system);
            return system[system.IndexOf("\n\n", StringComparison.Ordinal)..^CoachPrompt.Manner(coach, moment).Length];
        }
        var (system, user) = CoachPrompt.Build(game, "John");
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            var prompt = CoachPrompt.Build(game, "John", coach);
            Assert.Equal(Rules(system, CoachId.John), Rules(prompt.System, coach));
            Assert.Equal(user, prompt.User); // the coach never touches the numbers
            Assert.StartsWith($"You are John Debrief ({Coaches.Of(coach).Pronouns.Label}), ", prompt.System);
            Assert.Contains("No swearing, no slurs, nothing about the player's looks, family or life", prompt.System);
        }
    }

    /// <summary>Issue 84: both prompts describe how the coach talks and what the stats mean, and quote no line a model would repeat.</summary>
    [Fact]
    public void Both_prompts_describe_the_voice_and_the_stats_without_an_example_line()
    {
        // one game per kind of call, so every variant of the rules is read
        foreach (var game in new[]
                 {
                     DashboardFixture.Game(At, win: true), DashboardFixture.Game(At, win: false, dc: 5), DashboardFixture.Game(At, win: false, dc: 1),
                     DashboardFixture.Game(At, win: false, mateMinutes: 1), DashboardFixture.Game(At, win: false, mateIdle: 30),
                     DashboardFixture.Game(At, win: false, mateMissed: 5),
                 })
        foreach (var coach in Enum.GetValues<CoachId>())
            foreach (var system in new[] { CoachPrompt.Build(game, "John", coach).System,
                         CoachPrompt.BuildSession(Baseline.Session([game], [], TimeSpan.FromMinutes(6)), "John", coach).System })
            {
                Assert.Contains("saying this out loud", system);
                Assert.Contains("both went for the same ball", system);
                Assert.DoesNotContain("catchphrases", system); // sayings and memes are welcome
                Assert.DoesNotContain('"', system);
            }
    }

    [Fact]
    public void Some_games_invite_a_saying_or_a_meme_and_the_same_game_always_gets_the_same_prompt()
    {
        var systems = Enumerable.Range(0, 48).Select(i => CoachPrompt.Build(DashboardFixture.Game(At, win: true, length: 300 + i), "John").System).ToList();
        Assert.True(systems.Distinct().Count() > 4); // the shape changes too
        Assert.InRange(systems.Count(s => s.Contains("This time, work in")), 16, 32);
        Assert.Equal(systems[0], CoachPrompt.Build(DashboardFixture.Game(At, win: true, length: 300), "John").System);
    }

    [Fact]
    public void Prompt_carries_the_dashboard_focus_and_the_stat_to_fix_so_double_commits_do_not_drown_the_rest()
    {
        var game = DashboardFixture.Game(At, win: true, dc: 7);
        var usual = new GameVsUsual(true, 12,
        [
            new("double_commits", "Double commits", 7, 7.4, true, false),     // about usual: nothing to say
            new("missed_shots", "Missed shots", 4, 1, true, false),           // far worse than usual
        ]);
        var focus = new WinLossStat("missed_shots", "Missed shots", 0.5, 2.0, true);

        var (system, user) = CoachPrompt.Build(game, "John", usual: usual, focus: focus);
        using var stats = JsonDocument.Parse(user);

        Assert.Equal("missed_shots", stats.RootElement.GetProperty("fix").GetString());
        var f = stats.RootElement.GetProperty("focus");
        Assert.Equal("missed_shots", f.GetProperty("stat").GetString());
        Assert.Equal((0.5, 2.0), (f.GetProperty("per_win").GetDouble(), f.GetProperty("per_loss").GetDouble()));
        // one double commit count and the one while behind, not four variants of the same thing
        Assert.False(stats.RootElement.TryGetProperty("dc_strict", out _));
        Assert.False(stats.RootElement.TryGetProperty("dc_def", out _));
        Assert.Contains("the stat named in fix", system);
        Assert.Contains("focus", system);
        Assert.Contains("Leave every other stat out", system);
    }

    [Fact]
    public void Without_a_baseline_or_focus_the_prompt_names_neither()
    {
        using var stats = JsonDocument.Parse(CoachPrompt.Build(DashboardFixture.Game(At, win: false, dc: 1), "John").User);
        Assert.False(stats.RootElement.TryGetProperty("fix", out _));
        Assert.False(stats.RootElement.TryGetProperty("focus", out _));
    }

    [Fact]
    public void An_untracked_player_still_gets_result_and_score()
    {
        var game = DashboardFixture.Game(At, win: true) with { Me = "someone else" };
        using var stats = JsonDocument.Parse(CoachPrompt.Build(game, "John").User);
        Assert.Equal("win", stats.RootElement.GetProperty("result").GetString());
        Assert.False(stats.RootElement.TryGetProperty("double_commits", out _));
    }

    [Theory]
    [InlineData("  \"Four double commits. Sit back.\"\n", "Four double commits. Sit back.")]
    [InlineData("“Two lines\nbecome one.”", "Two lines become one.")]
    [InlineData("", "")]
    public void Clean_trims_quotes_and_line_breaks(string reply, string take) => Assert.Equal(take, CoachPrompt.Clean(reply));

    [Fact]
    public void Clean_cuts_a_long_reply_at_a_word()
    {
        var take = CoachPrompt.Clean(string.Join(' ', Enumerable.Repeat("double commit,", 40)));
        Assert.True(take.Length <= CoachPrompt.MaxTake, take);
        Assert.Matches(@" (double|commit)…$", take); // a whole word, no dangling comma
    }

    static GameVsUsual Usual(RocketLeagueMetrics game) =>
        Baseline.Compare(game, [.. DashboardFixture.History(At.AddDays(-1)).Games(), game]);

    /// <summary>B11: with the usual game the take's numbers gain the usual ones; without, the prompt is #2's exactly.</summary>
    [Fact]
    public void The_take_prompt_carries_your_usual_numbers_when_given()
    {
        var game = DashboardFixture.Game(At, win: false, dc: 4);
        var usual = Usual(game);
        var call = GameCall.For(game, usual); // the same call, so only the numbers can differ
        var plain = CoachPrompt.Build(game, "John", CoachId.Tm8, call: call);
        var with = CoachPrompt.Build(game, "John", CoachId.Tm8, usual, call: call);

        Assert.Equal(plain.System, with.System);
        Assert.Equal(plain, CoachPrompt.Build(game, "John", CoachId.Tm8, null, call: call));
        using var json = JsonDocument.Parse(with.User);
        Assert.Equal(usual.UsualCount, json.RootElement.GetProperty("usual_games").GetInt32());
        Assert.Equal(Math.Round(usual.Stats.Single(s => s.Key == "double_commits").Usual!.Value, 1),
            json.RootElement.GetProperty("usual_double_commits").GetDouble());
        Assert.True(json.RootElement.TryGetProperty("usual_missed_shots", out _));
        Assert.False(json.RootElement.TryGetProperty("usual_dc_behind", out _)); // only when it is the fix
        Assert.True(json.RootElement.TryGetProperty("usual_pct_zero_boost", out _));
        using var bare = JsonDocument.Parse(plain.User);
        Assert.False(bare.RootElement.TryGetProperty("usual_games", out _));
    }

    [Fact]
    public void The_first_of_its_kind_has_no_usual_numbers_to_send()
    {
        var game = DashboardFixture.Game(At, win: true);
        using var json = JsonDocument.Parse(CoachPrompt.Build(game, "John", usual: Baseline.Compare(game, [game])).User);
        Assert.Equal(0, json.RootElement.GetProperty("usual_games").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("usual_double_commits", out _));
    }

    /// <summary>B10: the session request ends with the saved coach's manner and carries tonight against the usual win and loss.</summary>
    [Theory]
    [InlineData(CoachId.John)]
    [InlineData(CoachId.Marzipan)]
    [InlineData(CoachId.Tm8)]
    public void The_session_prompt_uses_the_coach_and_tonights_numbers(CoachId coach)
    {
        RocketLeagueMetrics[] tonight = [DashboardFixture.Game(At.AddMinutes(-20), win: false, dc: 4), DashboardFixture.Game(At, win: true, dc: 6)];
        var session = Baseline.Session(tonight, DashboardFixture.History(At.AddDays(-1)).Games(), TimeSpan.FromMinutes(41));
        var (system, user) = CoachPrompt.BuildSession(session, "Agnes", coach);

        Assert.Contains("You are Agnes Debrief", system);
        Assert.Contains("No swearing", system);
        Assert.Contains("under 220 characters", system);
        Assert.EndsWith(CoachPrompt.Manner(coach, CoachPrompt.Moment.Fix), system);
        using var json = JsonDocument.Parse(user);
        var root = json.RootElement;
        Assert.Equal((1, 1, 41), (root.GetProperty("wins").GetInt32(), root.GetProperty("losses").GetInt32(), root.GetProperty("minutes_played").GetInt32()));
        Assert.Equal(6, root.GetProperty("tonights_wins").GetProperty("double_commits").GetDouble());
        Assert.Equal(session.InWins!.UsualCount, root.GetProperty("tonights_wins").GetProperty("usual_games").GetInt32());
        Assert.True(root.GetProperty("tonights_losses").TryGetProperty("usual_double_commits", out _));
    }

    [Fact]
    public void A_session_without_wins_sends_no_wins_group()
    {
        var session = Baseline.Session([DashboardFixture.Game(At, win: false)], [], TimeSpan.FromMinutes(6));
        using var json = JsonDocument.Parse(CoachPrompt.BuildSession(session, "John").User);
        Assert.False(json.RootElement.TryGetProperty("tonights_wins", out _));
        Assert.False(json.RootElement.GetProperty("tonights_losses").TryGetProperty("usual_double_commits", out _));
    }
}
