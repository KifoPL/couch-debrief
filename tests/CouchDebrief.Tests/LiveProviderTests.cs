using System.Net.Http;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>
/// Asks each named provider for a real take with its default model. Skipped unless its key is in the environment
/// (COUCH_LIVE_OPENAI_KEY, COUCH_LIVE_ANTHROPIC_KEY, COUCH_LIVE_GEMINI_KEY); run by hand before changing a preset.
/// </summary>
public class LiveProviderTests
{
    sealed class LiveKeyFactAttribute : FactAttribute
    {
        public LiveKeyFactAttribute(string variable)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))) Skip = $"Set {variable} to ask the provider for real.";
        }
    }

    static readonly CouchDebrief.RocketLeague.RocketLeagueMetrics Game = DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false);

    static async Task Takes(AiProvider provider, string variable)
    {
        var key = Environment.GetEnvironmentVariable(variable)!.Trim();
        var settings = new Settings { AiBaseUrl = provider.BaseUrl, AiModel = provider.Model, AiKeyProtected = "x" };
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        var take = await CoachClient.AskAsync(http, settings, key, Game, default);
        Assert.False(string.IsNullOrWhiteSpace(take));

        // A wrong key must read as a bad key, not as "Couldn't reach the AI".
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskAsync(http, settings, key[..^4] + "zzzz", Game, default));
        Assert.Equal(TakeState.BadKey, e.Kind);
    }

    [LiveKeyFact("COUCH_LIVE_OPENAI_KEY")]
    public Task OpenAI_answers() => Takes(AiProvider.OpenAi, "COUCH_LIVE_OPENAI_KEY");

    [LiveKeyFact("COUCH_LIVE_ANTHROPIC_KEY")]
    public Task Anthropic_answers() => Takes(AiProvider.Anthropic, "COUCH_LIVE_ANTHROPIC_KEY");

    [LiveKeyFact("COUCH_LIVE_GEMINI_KEY")]
    public Task Gemini_answers() => Takes(AiProvider.Gemini, "COUCH_LIVE_GEMINI_KEY");
}
