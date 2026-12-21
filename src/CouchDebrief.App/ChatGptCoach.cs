using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using CouchDebrief.App.ViewModels;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>
/// The coach through the player's own ChatGPT plan: the Responses API with the Sign in with ChatGPT access token, <c>store: false</c>
/// and <c>stream: true</c> (both required), a take only on <c>response.completed</c>. The model is the first one
/// <c>GET /v1/models</c> lists for the account. As OpenAI's devkit does it (packages/local/src/responses.ts, models.ts, errors.ts).
/// </summary>
public static class ChatGptCoach
{
    const string Api = "https://api.openai.com/v1";

    /// <summary>An error OpenAI answered with: the HTTP status, <c>error.code</c> (or OAuth's <c>error</c>), and Retry-After.</summary>
    public sealed class ApiException(int status, string? code, TimeSpan? retryAfter = null) : Exception($"{status} {code}")
    {
        public int Status { get; } = status;
        public string? Code { get; } = code?.Replace("subscription_sharing_v2_", "subscription_sharing_"); // older names of the same codes
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }

    /// <summary>
    /// Asks the plan with the system and user prompt and returns the cleaned take. Throws <see cref="CoachTakeException"/>: a used-up
    /// plan is UsedUp, a sign-in OpenAI turned down BadKey, a rate limit RateLimited, anything else Failed. Never switches to a key.
    /// </summary>
    public static async Task<string> AskAsync(HttpClient http, string access, string system, string user, CancellationToken ct)
    {
        try { return CoachPrompt.Clean(await SendAsync(http, access, system, user, ct)) is { Length: > 0 } take ? take : throw new CoachTakeException(TakeState.Failed); }
        catch (ApiException e) { throw Classify(e); }
    }

    /// <summary>
    /// The saved connection, refreshed first when it is about to run out; the new pair is saved (encrypted, like the key) through
    /// <paramref name="save"/>, which applies the change to the app's settings of that moment. Throws <see cref="CoachTakeException"/>:
    /// BadKey when there is no usable connection or OpenAI won't refresh it; RateLimited when OpenAI is too busy to refresh it now
    /// (nothing is saved, so the connection is kept); NoKey when the refresh no longer grants plan usage (the
    /// player turned it off on ChatGPT), after saving plan usage as off, so the main window asks to turn it on again.
    /// </summary>
    public static async Task<ChatGptToken> FreshTokenAsync(Core.Settings settings, Func<ChatGptToken, CancellationToken, Task<ChatGptToken>> refresh,
        DateTimeOffset now, Func<Func<Core.Settings, Core.Settings>, Task> save, CancellationToken ct)
    {
        var token = ChatGptToken.FromJson(ApiKeyProtector.Unprotect(settings.ChatGptTokenProtected)) ?? throw new CoachTakeException(TakeState.BadKey);
        if (!token.NeedsRefresh(now)) return token;
        try { token = await refresh(token, ct); }
        catch (ChatGptSignInException) { throw new CoachTakeException(TakeState.BadKey); }
        catch (ApiException e) { throw Classify(e); } // a 429: try again later, the saved connection stays
        var saved = ApiKeyProtector.Protect(token.ToJson());
        var plan = token.PlanUsage;
        await save(s => s with { ChatGptTokenProtected = saved, ChatGptPlanUsage = plan });
        return plan ? token : throw new CoachTakeException(TakeState.NoKey);
    }

    /// <summary>One tiny call right after sign-in, so a plan that can't be used in apps shows in Settings rather than on the first game.
    /// Throws <see cref="ChatGptSignInException"/> NotEligible, or Failed when OpenAI turns the fresh sign-in down; a spent or busy plan
    /// still is a plan.</summary>
    public static async Task CheckPlanAsync(HttpClient http, string access, string email, CancellationToken ct)
    {
        try { await SendAsync(http, access, "Reply with the single word OK.", "OK?", ct); }
        catch (ApiException e) when (e.Code == "subscription_sharing_user_not_eligible") { throw new ChatGptSignInException(ChatGptState.NotEligible, email); }
        catch (ApiException e) when (Classify(e).Kind == TakeState.BadKey) { throw new ChatGptSignInException(ChatGptState.Failed); }
        catch (Exception e) when (e is ApiException or CoachTakeException) { }
    }

    /// <summary>
    /// What an OpenAI error means for the coach. The plan's limit (429 subscription_sharing_usage_limit_exceeded) is UsedUp, with no
    /// reset time and no retry; an account OpenAI no longer accepts (401, subscription_sharing_invalid_user, chatpass_v2_*, or a plan
    /// that can't be used in apps) is BadKey, "sign in again"; another 429 is RateLimited. Anything else, including OpenAI being
    /// briefly unavailable (503), is Failed, which the player can try again.
    /// </summary>
    public static CoachTakeException Classify(ApiException e) => e.Code switch
    {
        "subscription_sharing_usage_limit_exceeded" => new(TakeState.UsedUp),
        "subscription_sharing_invalid_user" or "subscription_sharing_user_not_eligible" or "invalid_token" or "invalid_api_key" => new(TakeState.BadKey),
        { } c when c.StartsWith("chatpass_v2_", StringComparison.Ordinal) => new(TakeState.BadKey),
        _ when e.Status == 401 => new(TakeState.BadKey),
        _ when e.Status == 429 => new(TakeState.RateLimited, e.RetryAfter),
        _ => new(TakeState.Failed),
    };

    /// <summary>The model's reply text. Throws <see cref="ApiException"/> for an error status or a failed stream,
    /// <see cref="CoachTakeException"/> (Failed) for a stream that ends without completing.</summary>
    static async Task<string> SendAsync(HttpClient http, string access, string system, string user, CancellationToken ct)
    {
        var model = await ModelAsync(http, access, ct);
        var body = new JsonObject
        {
            ["model"] = model,
            ["instructions"] = system, // the devkit's place for system guidance: input takes user, assistant and developer only
            ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
            ["store"] = false,
            ["stream"] = true,
        };
        using var request = Request(HttpMethod.Post, "/responses", access);
        request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, ct);

        var text = new System.Text.StringBuilder();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            JsonNode? e;
            try { e = JsonNode.Parse(line[5..].Trim()); }
            catch (JsonException) { throw new CoachTakeException(TakeState.Failed); }
            switch ((string?)e?["type"])
            {
                case "response.output_text.delta": text.Append((string?)e!["delta"]); break;
                case "response.completed": return text.ToString();
                case "response.failed": throw Error((int)response.StatusCode, e!["response"]);
                case "error": throw Error((int)response.StatusCode, e);
                case "response.incomplete": throw new CoachTakeException(TakeState.Failed);
            }
        }
        throw new CoachTakeException(TakeState.Failed); // the stream ended before response.completed
    }

    /// <summary>The first model the account lists for apps (<c>visibility == "list"</c>); its <c>slug</c> is what the API takes.</summary>
    public static async Task<string> ModelAsync(HttpClient http, string access, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, "/models", access);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, ct);
        try
        {
            var models = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["models"]?.AsArray() ?? [];
            return models.Select(m => m as JsonObject).FirstOrDefault(m => (string?)m?["visibility"] == "list") is { } first
                   && (string?)first["slug"] is { Length: > 0 } slug ? slug : throw new CoachTakeException(TakeState.Failed);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new CoachTakeException(TakeState.Failed); }
    }

    static HttpRequestMessage Request(HttpMethod method, string path, string access)
    {
        var request = new HttpRequestMessage(method, Api + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return request;
    }

    static async Task<ApiException> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        JsonNode? body;
        try { body = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)); }
        catch (JsonException) { body = null; }
        return Error((int)response.StatusCode, body, CoachClient.RetryAfter(response));
    }

    /// <summary>Digs the code out of <c>{"error": {"code"}}</c>, <c>{"detail": {...}}</c> or OAuth's <c>{"error": "code"}</c>. A plain
    /// <c>{"detail": "text"}</c> has no code: only its status counts.</summary>
    static ApiException Error(int status, JsonNode? body, TimeSpan? retryAfter = null)
    {
        var detail = body as JsonObject;
        for (var depth = 0; depth < 4 && detail is not null; depth++)
        {
            if (detail["error"] is JsonObject error) detail = error;
            else if (detail["detail"] is JsonObject inner) detail = inner;
            else break;
        }
        var code = detail?["error"] is JsonValue e && e.TryGetValue<string>(out var oauth) ? oauth
            : detail?["code"] is JsonValue c && c.TryGetValue<string>(out var api) ? api : null;
        return new ApiException(status, code, retryAfter);
    }
}
