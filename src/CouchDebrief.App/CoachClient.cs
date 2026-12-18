using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>Asks any OpenAI-compatible chat completions endpoint for the coach's take on one game, or his sum-up of a session.</summary>
public static class CoachClient
{
    /// <summary>
    /// Returns the cleaned take, or throws <see cref="CoachTakeException"/>: 401/403 is a bad key, 429 is rate limited,
    /// a bad status or an empty reply is <see cref="TakeState.Failed"/>. Cancellation (the caller's timeout) passes through.
    /// With <paramref name="usual"/> the prompt also carries the player's usual game with the same result.
    /// </summary>
    public static Task<string> AskAsync(HttpClient http, Settings settings, string? key, RocketLeagueMetrics game, CancellationToken ct,
        GameVsUsual? usual = null)
    {
        var (system, user) = CoachPrompt.Build(game, settings.CoachFirst, settings.CoachTone, usual);
        return SendAsync(http, settings, key, system, user, ct);
    }

    /// <summary>The coach's sum-up of a session against the player's usual games; same errors as <see cref="AskAsync"/>.</summary>
    public static Task<string> AskSessionAsync(HttpClient http, Settings settings, string? key, SessionVsUsual session, CancellationToken ct)
    {
        var (system, user) = CoachPrompt.BuildSession(session, settings.CoachFirst, settings.CoachTone);
        return SendAsync(http, settings, key, system, user, ct);
    }

    static async Task<string> SendAsync(HttpClient http, Settings settings, string? key, string system, string user, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(key)) throw new CoachTakeException(TakeState.BadKey); // saved by another Windows user: ask again
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.AiBaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = JsonContent.Create(new
            {
                model = settings.AiModel,
                max_tokens = 120,
                temperature = 0.8,
                messages = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new CoachTakeException(TakeState.BadKey);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var after = response.Headers.RetryAfter;
            var wait = after?.Delta ?? (after?.Date is { } at ? at - DateTimeOffset.UtcNow : null);
            throw new CoachTakeException(TakeState.RateLimited, wait > TimeSpan.Zero ? wait : null);
        }
        if (!response.IsSuccessStatusCode) throw new CoachTakeException(TakeState.Failed);

        // Network errors and odd bodies throw on their own; the view model shows any of them as "Couldn't reach the AI."
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var take = CoachPrompt.Clean(body.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "");
        return take.Length > 0 ? take : throw new CoachTakeException(TakeState.Failed);
    }
}
