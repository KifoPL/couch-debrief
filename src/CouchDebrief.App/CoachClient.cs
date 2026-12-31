using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>Asks any OpenAI-compatible chat completions endpoint for the coach's take on one game, his sum-up of a session, or an answer to the player.</summary>
public static class CoachClient
{
    /// <summary>
    /// Returns the cleaned take, or throws <see cref="CoachTakeException"/>: 401/403 (or Gemini's 400 naming the key) is a bad key, 429 is rate limited,
    /// a bad status or an empty reply is <see cref="TakeState.Failed"/>. Cancellation (the caller's timeout) passes through.
    /// With <paramref name="usual"/> the prompt also carries the player's usual game with the same result.
    /// With <see cref="Settings.UseCopilot"/> the prompt goes to <paramref name="copilot"/> (system, user) instead of the endpoint, and with
    /// <see cref="Settings.UseChatGpt"/> to <paramref name="chatGpt"/>.
    /// With <paramref name="soFar"/> the reply is streamed: it gets the raw text so far with every piece, on any thread, and a shorter text when the source
    /// starts again. What is returned is the same either way.
    /// </summary>
    public static Task<string> AskAsync(HttpClient http, Settings settings, string? key, RocketLeagueMetrics game, CancellationToken ct,
        GameVsUsual? usual = null, PlanAsk? copilot = null, WinLossStat? focus = null, PlanAsk? chatGpt = null, GameCall? call = null, string? goal = null,
        Action<string>? soFar = null)
    {
        var (system, user) = CoachPrompt.Build(game, settings.CoachFirst, settings.CoachTone, usual, focus, settings.CoachVariant, call, goal);
        return SendAsync(http, settings, key, system, user, copilot, chatGpt, soFar, ct);
    }

    /// <summary>Asks about a game in the window: with the numbers and the call its card shows, and the focus of its own mode.</summary>
    public static Task<string> AskAsync(HttpClient http, MainViewModel vm, RocketLeagueMetrics game, CancellationToken ct, PlanAsk? copilot = null, PlanAsk? chatGpt = null,
        Action<string>? soFar = null)
    {
        var entry = vm.Replays.FirstOrDefault(r => ReferenceEquals(r.Game, game));
        return AskAsync(http, vm.Settings, ApiKeyProtector.Unprotect(vm.Settings.AiKeyProtected), game, ct,
            entry?.Vs ?? Baseline.Compare(game, vm.History.AllGames()), copilot, vm.FocusFor(game), chatGpt, entry?.Call, vm.GoalFix, soFar);
    }

    /// <summary>The coach's sum-up of a session against the player's usual games; same errors as <see cref="AskAsync"/>.</summary>
    public static Task<string> AskSessionAsync(HttpClient http, Settings settings, string? key, SessionVsUsual session, CancellationToken ct,
        PlanAsk? copilot = null, PlanAsk? chatGpt = null, string? goal = null, Action<string>? soFar = null)
    {
        var (system, user) = CoachPrompt.BuildSession(session, settings.CoachFirst, settings.CoachTone, settings.CoachVariant, goal);
        return SendAsync(http, settings, key, system, user, copilot, chatGpt, soFar, ct);
    }

    /// <summary>The coach's words on a finished 15-game goal, whose verdict is already decided; same errors as <see cref="AskAsync"/>.</summary>
    public static Task<string> AskGoalAsync(HttpClient http, Settings settings, string? key, Goal goal, CancellationToken ct,
        PlanAsk? copilot = null, PlanAsk? chatGpt = null)
    {
        var (system, user) = CoachPrompt.BuildGoal(goal, settings.CoachFirst, settings.CoachTone, settings.CoachVariant);
        return SendAsync(http, settings, key, system, user, copilot, chatGpt, null, ct);
    }

    /// <summary>The reply budget of an answer where a take's is smaller (Custom): 600 characters of Polish fit.</summary>
    const int AnswerTokens = 300;

    /// <summary>The coach's answer to the player's question, with the exchanges before it; same errors as <see cref="AskAsync"/>.</summary>
    public static Task<string> AskQuestionAsync(HttpClient http, Settings settings, string? key, AskFacts facts, IReadOnlyList<(string Question, string Answer)> earlier,
        string question, CancellationToken ct, PlanAsk? copilot = null, PlanAsk? chatGpt = null, Action<string>? soFar = null)
    {
        var (system, user) = CoachPrompt.BuildAsk(facts, earlier, question, settings.CoachFirst, settings.CoachTone, settings.CoachVariant);
        return SendAsync(http, settings, key, system, user, copilot, chatGpt, soFar, ct, CoachPrompt.MaxAnswer, AnswerTokens);
    }

    /// <summary>Asks the player's plan (<see cref="CopilotCoach"/> or <see cref="ChatGptCoach"/>) with a system and a user prompt; <paramref name="soFar"/> as in <see cref="AskAsync"/>.</summary>
    public delegate Task<string> PlanAsk(string system, string user, Action<string>? soFar, CancellationToken ct);

    /// <param name="maxLength">Longest text returned, in characters.</param>
    /// <param name="minTokens">Raises a provider's smaller reply budget to this.</param>
    static async Task<string> SendAsync(HttpClient http, Settings settings, string? key, string system, string user, PlanAsk? copilot,
        PlanAsk? chatGpt, Action<string>? soFar, CancellationToken ct, int maxLength = CoachPrompt.MaxTake, int minTokens = 0)
    {
        var text = CoachPrompt.Clean(await ReplyAsync(http, settings, key, system, user, copilot, chatGpt, soFar, ct, minTokens), maxLength);
        return text.Length > 0 ? text : throw new CoachTakeException(TakeState.Failed);
    }

    /// <summary>The endpoint, model and key that last refused to stream and then answered whole; asked whole until the app closes or one of them changes.</summary>
    static (string Url, string Model, string Key)? _wholeOnly;

    static async Task<string> ReplyAsync(HttpClient http, Settings settings, string? key, string system, string user, PlanAsk? copilot,
        PlanAsk? chatGpt, Action<string>? soFar, CancellationToken ct, int minTokens)
    {
        if (settings.UseChatGpt) return await (chatGpt ?? throw new CoachTakeException(TakeState.BadKey))(system, user, soFar, ct);
        if (settings.UseCopilot) return await (copilot ?? throw new CoachTakeException(TakeState.BadKey))(system, user, soFar, ct);
        if (string.IsNullOrEmpty(key)) throw new CoachTakeException(TakeState.BadKey); // saved by another Windows user: ask again
        var asked = (settings.AiBaseUrl, settings.AiModel, key);
        if (_wholeOnly == asked) soFar = null;
        // The request fits the provider the endpoint belongs to; Custom gets the same request as always.
        var provider = AiProvider.FromUrl(settings.AiBaseUrl);
        var body = new JsonObject { ["model"] = settings.AiModel, [provider.TokenField] = Math.Max(provider.MaxTokens, minTokens) };
        if (provider.Temperature) body["temperature"] = 0.8;
        if (provider.EffortFor(settings.AiModel) is { } effort) body["reasoning_effort"] = effort;
        body["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = user });
        if (soFar is not null) body["stream"] = true;
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.AiBaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, soFar is null ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new CoachTakeException(TakeState.BadKey);
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new CoachTakeException(TakeState.RateLimited, RetryAfter(response));
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            // Gemini answers a bad key with 400 INVALID_ARGUMENT (a JSON array body), not 401.
            var error = await response.Content.ReadAsStringAsync(ct);
            if (error.Contains("API_KEY_INVALID", StringComparison.Ordinal) || error.Contains("valid API key", StringComparison.OrdinalIgnoreCase))
                throw new CoachTakeException(TakeState.BadKey);
            // OpenAI does not stream some models to an organization that is not verified; without streaming they answer.
            if (soFar is not null && Regex.IsMatch(error, @"\bstream(ing)?\b", RegexOptions.IgnoreCase))
            {
                var whole = await ReplyAsync(http, settings, key, system, user, copilot, chatGpt, null, ct, minTokens);
                _wholeOnly = asked; // only now: the refusal was about streaming
                return whole;
            }
            throw new CoachTakeException(TakeState.Failed);
        }
        if (!response.IsSuccessStatusCode) throw new CoachTakeException(TakeState.Failed);

        var content = await response.Content.ReadAsStreamAsync(ct);
        if (soFar is not null)
        {
            // An endpoint that does not know "stream" answers with the whole reply as JSON.
            (var json, content) = await EventStream.PeekAsync(content, ct);
            if (!json) return await StreamedAsync(content, soFar, ct);
        }

        // Network errors and odd bodies throw on their own; the view model shows any of them as "Couldn't reach the AI."
        using var reply = await JsonDocument.ParseAsync(content, cancellationToken: ct);
        return reply.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    /// <summary>The text of a streamed reply. A <c>finish_reason</c> or <c>[DONE]</c> makes it whole; an end without one, or an error on the way, throws.</summary>
    static async Task<string> StreamedAsync(Stream body, Action<string> soFar, CancellationToken ct)
    {
        var text = new System.Text.StringBuilder();
        await foreach (var e in EventStream.ReadAsync(body, ct).ConfigureAwait(false))
        {
            if (e is null) return text.ToString();
            if (e["error"] is { } error) throw new CoachTakeException(KindOf(error));
            if (e["choices"] is not JsonArray { Count: > 0 } choices) continue; // only the usage
            if ((string?)choices[0]?["delta"]?["content"] is { Length: > 0 } piece) soFar(text.Append(piece).ToString());
            if ((string?)choices[0]?["finish_reason"] is { Length: > 0 } reason)
                return reason == "error" ? throw new CoachTakeException(TakeState.Failed) : text.ToString();
        }
        throw new CoachTakeException(TakeState.Failed);
    }

    /// <summary>An error inside a stream means what its status code would have meant before it. The code is a number (OpenRouter, Gemini) or, like the
    /// type, a word; the words are OpenAI's, Anthropic's, Gemini's and OpenRouter's for 401 and 403, and for 429.</summary>
    static TakeState KindOf(JsonNode error)
    {
        foreach (var name in (string[])["code", "type", "status"])
            switch ((error as JsonObject)?[name]?.ToString().ToLowerInvariant())
            {
                case "401" or "403" or "invalid_api_key" or "authentication_error" or "permission_error" or "authentication" or "unauthenticated" or "permission_denied":
                    return TakeState.BadKey;
                case "429" or "rate_limit_exceeded" or "rate_limit_error" or "insufficient_quota" or "slow_down" or "credit_balance_exhausted" or "resource_exhausted"
                    or "organization_spend_limit_exceeded" or "project_spend_limit_exceeded" or "api_key_spend_limit_exceeded" or "organization_usage_limit_exceeded":
                    return TakeState.RateLimited;
            }
        return TakeState.Failed;
    }

    /// <summary>How long a 429 asks to wait: Retry-After as seconds or as a date; null when absent or already past.</summary>
    internal static TimeSpan? RetryAfter(HttpResponseMessage response, DateTimeOffset? now = null)
    {
        var after = response.Headers.RetryAfter;
        var wait = after?.Delta ?? (after?.Date is { } at ? at - (now ?? DateTimeOffset.UtcNow) : null);
        return wait > TimeSpan.Zero ? wait : null;
    }
}
