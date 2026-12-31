using System.Net;
using System.Net.Http;
using System.Text.Json;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

public class CoachClientTests
{
    sealed class Endpoint(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request, await request.Content!.ReadAsStringAsync(ct)));
            return answer(request);
        }
    }

    static readonly Settings Configured = new() { AiBaseUrl = "https://ai.test/v1/", AiModel = "some/model", AiKeyProtected = "x" };
    static readonly CouchDebrief.RocketLeague.RocketLeagueMetrics Game = DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false);

    static HttpResponseMessage Reply(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })),
    };

    static async Task<CoachTakeException> Fails(HttpResponseMessage response)
    {
        using var http = new HttpClient(new Endpoint(_ => response));
        return await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskAsync(http, Configured, "sk-test", Game, default));
    }

    [Fact]
    public async Task Posts_the_prompt_to_chat_completions_and_returns_the_clean_take()
    {
        var endpoint = new Endpoint(_ => Reply("  \"Four double commits. Sit back when you're behind.\"  "));
        using var http = new HttpClient(endpoint);

        var take = await CoachClient.AskAsync(http, Configured, "sk-test", Game, default);

        Assert.Equal("Four double commits. Sit back when you're behind.", take);
        var (request, body) = Assert.Single(endpoint.Seen);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://ai.test/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString());
        using var json = JsonDocument.Parse(body);
        Assert.Equal("some/model", json.RootElement.GetProperty("model").GetString());
        Assert.Equal(120, json.RootElement.GetProperty("max_tokens").GetInt32());
        var messages = json.RootElement.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Contains("John Debrief", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", "gpt-6-luna", "max_completion_tokens", 1024, false, "none")]
    [InlineData("https://api.anthropic.com/v1", "claude-haiku-5-5", "max_tokens", 1024, false, null)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite", "max_tokens", 1024, true, null)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.8-flash", "max_tokens", 1024, true, "low")]
    [InlineData("https://openrouter.ai/api/v1", "some/model", "max_tokens", 120, true, null)] // Custom: the request as before
    public async Task Each_provider_gets_a_request_it_accepts(string url, string model, string tokenField, int tokens, bool temperature, string? effort)
    {
        var endpoint = new Endpoint(_ => Reply("Fine."));
        using var http = new HttpClient(endpoint);
        await CoachClient.AskAsync(http, Configured with { AiBaseUrl = url, AiModel = model }, "sk-test", Game, default);

        using var json = JsonDocument.Parse(Assert.Single(endpoint.Seen).Body);
        var root = json.RootElement;
        Assert.Equal(tokens, root.GetProperty(tokenField).GetInt32());
        Assert.Equal(tokenField == "max_tokens", root.TryGetProperty("max_tokens", out _));
        Assert.Equal(temperature, root.TryGetProperty("temperature", out _));
        Assert.Equal(effort, root.TryGetProperty("reasoning_effort", out var e) ? e.GetString() : null);
    }

    [Fact]
    public async Task Geminis_400_for_a_bad_key_is_a_bad_key_and_other_400s_fail()
    {
        const string badKey = """[{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}]""";
        Assert.Equal(TakeState.BadKey, (await Fails(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(badKey) })).Kind);
        Assert.Equal(TakeState.Failed, (await Fails(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":{"message":"bad model"}}""") })).Kind);
    }

    [Theory]
    [InlineData(CoachId.Marzipan)]
    [InlineData(CoachId.John)]
    [InlineData(CoachId.Tm8)]
    public async Task Sends_the_system_prompt_for_the_saved_coach(CoachId coach)
    {
        var endpoint = new Endpoint(_ => Reply("Sit back."));
        using var http = new HttpClient(endpoint);

        await CoachClient.AskAsync(http, Configured with { Coach = coach }, "sk-test", Game, default);

        using var json = JsonDocument.Parse(Assert.Single(endpoint.Seen).Body);
        var messages = json.RootElement.GetProperty("messages");
        var expected = CouchDebrief.RocketLeague.CoachPrompt.Build(Game, Coaches.Of(coach).Name, coach);
        Assert.Equal(expected.System, messages[0].GetProperty("content").GetString());
        Assert.Equal(expected.User, messages[1].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_refused_key_is_a_bad_key(HttpStatusCode status) =>
        Assert.Equal(TakeState.BadKey, (await Fails(new HttpResponseMessage(status))).Kind);

    [Fact]
    public async Task A_key_that_cannot_be_decrypted_is_a_bad_key_without_a_request()
    {
        var endpoint = new Endpoint(_ => Reply("unused"));
        using var http = new HttpClient(endpoint);
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskAsync(http, Configured, null, Game, default));
        Assert.Equal(TakeState.BadKey, e.Kind);
        Assert.Empty(endpoint.Seen);
    }

    [Fact]
    public async Task Rate_limited_carries_the_servers_wait()
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.Add("Retry-After", "8");
        var e = await Fails(response);
        Assert.Equal(TakeState.RateLimited, e.Kind);
        Assert.Equal(TimeSpan.FromSeconds(8), e.RetryAfter);
    }

    [Fact]
    public async Task Rate_limited_without_a_wait_leaves_it_to_the_default() =>
        Assert.Null((await Fails(new HttpResponseMessage(HttpStatusCode.TooManyRequests))).RetryAfter);

    [Theory]
    [InlineData(HttpStatusCode.NotFound)] // wrong model name on most endpoints
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Other_statuses_fail(HttpStatusCode status) =>
        Assert.Equal(TakeState.Failed, (await Fails(new HttpResponseMessage(status))).Kind);

    [Fact]
    public async Task An_empty_reply_fails() => Assert.Equal(TakeState.Failed, (await Fails(Reply("  \"\" "))).Kind);

    [Theory]
    [InlineData(CoachId.Marzipan)]
    [InlineData(CoachId.Tm8)]
    public async Task The_session_summary_goes_to_the_same_endpoint_as_the_saved_coach(CoachId coach)
    {
        var endpoint = new Endpoint(_ => Reply(" \"One win, two losses. Set it up first.\" "));
        using var http = new HttpClient(endpoint);
        var session = CouchDebrief.RocketLeague.Baseline.Session([Game], [], TimeSpan.FromMinutes(6));

        var summary = await CoachClient.AskSessionAsync(http, Configured with { Coach = coach }, "sk-test", session, default);

        Assert.Equal("One win, two losses. Set it up first.", summary);
        var (request, body) = Assert.Single(endpoint.Seen);
        Assert.Equal("https://ai.test/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString());
        using var json = JsonDocument.Parse(body);
        var expected = CouchDebrief.RocketLeague.CoachPrompt.BuildSession(session, Coaches.Of(coach).Name, coach);
        Assert.Equal(expected.System, json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal(expected.User, json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task The_session_summary_maps_errors_like_the_take()
    {
        using var http = new HttpClient(new Endpoint(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var session = CouchDebrief.RocketLeague.Baseline.Session([Game], [], TimeSpan.FromMinutes(6));
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskSessionAsync(http, Configured, "sk-test", session, default));
        Assert.Equal(TakeState.BadKey, e.Kind);
    }

    [Fact]
    public async Task The_take_can_carry_the_usual_game()
    {
        var endpoint = new Endpoint(_ => Reply("Sit back."));
        using var http = new HttpClient(endpoint);
        var usual = CouchDebrief.RocketLeague.Baseline.Compare(Game, [Game, DashboardFixture.Game(new(2026, 12, 16, 20, 0, 0), win: false, dc: 8)]);

        await CoachClient.AskAsync(http, Configured, "sk-test", Game, default, usual);

        using var json = JsonDocument.Parse(Assert.Single(endpoint.Seen).Body);
        Assert.Equal(CouchDebrief.RocketLeague.CoachPrompt.Build(Game, "John", usual: usual).User,
            json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task With_copilot_the_prompt_goes_to_copilot_and_nothing_to_the_endpoint()
    {
        var endpoint = new Endpoint(_ => throw new InvalidOperationException("no endpoint call with Copilot"));
        using var http = new HttpClient(endpoint);
        var asked = new List<(string System, string User)>();
        CoachClient.PlanAsk copilot = (system, user, _, _) => { asked.Add((system, user)); return Task.FromResult("Sit back when you're behind."); };
        var settings = Configured with { UseCopilot = true, CopilotTokenProtected = "t" };

        Assert.Equal("Sit back when you're behind.", await CoachClient.AskAsync(http, settings, null, Game, default, copilot: copilot));
        var (system, user) = CouchDebrief.RocketLeague.CoachPrompt.Build(Game, "John", settings.Coach);
        Assert.Equal((system, user), asked.Single());
        Assert.Empty(endpoint.Seen);
    }

    [Theory]
    [InlineData("authentication", "no_account", null, TakeState.BadKey)]
    [InlineData(null, null, "Request failed: 401 Unauthorized", TakeState.BadKey)]
    [InlineData("authorization", null, null, TakeState.BadKey)]
    [InlineData("policy", null, null, TakeState.BadKey)]
    [InlineData("quota", null, null, TakeState.UsedUp)]
    [InlineData("session_limits", "ai_credit_soft_cap_exhausted", null, TakeState.UsedUp)]
    [InlineData(null, null, "HTTP 402 Payment Required", TakeState.UsedUp)]
    [InlineData("rate_limit", "user_global_rate_limited", null, TakeState.RateLimited)]
    [InlineData("capacity", "flex_capacity_unavailable", null, TakeState.Failed)]
    [InlineData(null, null, "The pipe is broken.", TakeState.Failed)]
    [InlineData(null, null, "Unauthenticated request", TakeState.BadKey)]
    [InlineData(null, null, "Could not load the authentication module.", TakeState.Failed)]
    [InlineData(null, null, "Reauthentication cache is corrupt.", TakeState.Failed)]
    public void Copilot_errors_map_to_take_states(string? type, string? code, string? message, TakeState expected) =>
        Assert.Equal(expected, CopilotCoach.Classify(type, code, null, message).Kind);

    [Fact]
    public void A_copilot_rate_limit_keeps_its_wait() =>
        Assert.Equal(TimeSpan.FromSeconds(12), CopilotCoach.Classify("rate_limit", null, 12, null).RetryAfter);
}
