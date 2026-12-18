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
        Assert.EndsWith(CoachPrompt.ToneBlock(CoachTone.Honest), system);

        using var stats = JsonDocument.Parse(user);
        Assert.Equal("loss", stats.RootElement.GetProperty("result").GetString());
        Assert.Equal("1-3", stats.RootElement.GetProperty("score").GetString());
        Assert.Equal("5:00", stats.RootElement.GetProperty("length").GetString());
        Assert.Equal(4, stats.RootElement.GetProperty("double_commits").GetDouble());
        Assert.True(stats.RootElement.GetProperty("teammate_left_early").GetBoolean());
    }

    [Fact]
    public void Only_the_tone_block_depends_on_the_tone()
    {
        var (system, _) = CoachPrompt.Build(DashboardFixture.Game(At, win: true), "John", CoachTone.Honest);
        var rest = system[..^CoachPrompt.ToneBlock(CoachTone.Honest).Length];

        // Every tone shares the persona, the rules and the numbers; only the last block changes.
        var game = DashboardFixture.Game(At, win: true);
        var user = CoachPrompt.Build(game, "John", CoachTone.Honest).User;
        foreach (var tone in Enum.GetValues<CoachTone>())
        {
            var prompt = CoachPrompt.Build(game, "John", tone);
            Assert.Equal(rest + CoachPrompt.ToneBlock(tone), prompt.System);
            Assert.Equal(user, prompt.User); // the tone never touches the numbers
        }
        Assert.Contains("You are John Debrief", rest);
    }

    [Fact]
    public void Tones_differ_and_none_swears_or_hands_the_model_a_line()
    {
        var blocks = Enum.GetValues<CoachTone>().Select(CoachPrompt.ToneBlock).ToList();
        Assert.Equal(3, blocks.Distinct().Count());
        foreach (var tone in Enum.GetValues<CoachTone>())
            Assert.Contains("No swearing", CoachPrompt.Build(DashboardFixture.Game(At, win: false), "John", tone).System);
        // Attitude only: a quoted example would come back word for word.
        Assert.All(blocks, b => Assert.DoesNotContain('"', b));
        Assert.Contains("no catchphrases", CoachPrompt.Build(DashboardFixture.Game(At, win: false), "John").System);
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
}
