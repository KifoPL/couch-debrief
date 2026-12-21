using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>The coach through a ChatGPT plan, against a fake api.openai.com: the model list, the streamed Responses call and its errors.</summary>
public class ChatGptCoachTests
{
    const string Models = """{"models":[{"slug":"gpt-hidden","display_name":"Hidden","visibility":"hide"},{"slug":"gpt-6-luna","display_name":"GPT-6 Luna","visibility":"list"}]}""";

    sealed class FakeApi(Func<HttpResponseMessage> responses, string models = Models) : HttpMessageHandler
    {
        public readonly List<(string Url, string? Auth, string Body)> Calls = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Calls.Add((url, request.Headers.Authorization?.ToString(), request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return url == "https://api.openai.com/v1/models" ? new(HttpStatusCode.OK) { Content = new StringContent(models) }
                : url == "https://api.openai.com/v1/responses" ? responses() : new(HttpStatusCode.NotFound);
        }
    }

    static Func<HttpResponseMessage> Stream(params string[] events) => () => new(HttpStatusCode.OK)
    {
        Content = new StringContent(string.Concat(events.Select(e => $"event: x\ndata: {e}\n\n")), Encoding.UTF8, "text/event-stream"),
    };

    static Func<HttpResponseMessage> Status(int status, string body, int? retryAfter = null) => () =>
    {
        var r = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfter is { } s) r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(s));
        return r;
    };

    static Task<string> Ask(FakeApi api) => ChatGptCoach.AskAsync(new HttpClient(api), "at-1", "You are John.", "Game: lost 1-3.", default);

    [Fact]
    public async Task A_take_streams_from_the_first_listed_model_without_storing_anything()
    {
        var api = new FakeApi(Stream(
            """{"type":"response.created"}""",
            """{"type":"response.output_text.delta","delta":"Sit back "}""",
            """{"type":"response.output_text.delta","delta":"when you're behind."}""",
            """{"type":"response.completed","response":{}}"""));

        Assert.Equal("Sit back when you're behind.", await Ask(api));

        Assert.All(api.Calls, c => Assert.Equal("Bearer at-1", c.Auth));
        var body = JsonNode.Parse(api.Calls[1].Body)!;
        Assert.Equal("gpt-6-luna", (string?)body["model"]);
        Assert.False((bool)body["store"]!);
        Assert.True((bool)body["stream"]!);
        Assert.Equal("You are John.", (string?)body["instructions"]);
        Assert.Equal("user", (string?)body["input"]![0]!["role"]);
        Assert.Equal("Game: lost 1-3.", (string?)body["input"]![0]!["content"]);
    }

    [Theory]
    [InlineData("""{"type":"response.output_text.delta","delta":"Half a take"}""")] // ends without response.completed
    [InlineData("""{"type":"response.incomplete","response":{}}""")]
    public async Task Only_a_completed_stream_is_a_take(string last)
    {
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => Ask(new FakeApi(Stream(last))));
        Assert.Equal(TakeState.Failed, e.Kind);
    }

    public static TheoryData<int, string, TakeState> Errors => new()
    {
        { 429, """{"error":{"code":"subscription_sharing_usage_limit_exceeded","message":"limit"}}""", TakeState.UsedUp },
        { 401, """{"error":{"code":"subscription_sharing_invalid_user"}}""", TakeState.BadKey },
        { 403, """{"error":{"code":"chatpass_v2_scope_not_authorized"}}""", TakeState.BadKey },
        { 403, """{"error":{"code":"subscription_sharing_v2_user_not_eligible"}}""", TakeState.BadKey },
        { 401, """{"detail":"Unauthorized"}""", TakeState.BadKey },
        { 429, """{"error":{"code":"rate_limit_exceeded"}}""", TakeState.RateLimited },
        { 503, """{"error":{"code":"subscription_sharing_usage_unavailable"}}""", TakeState.Failed },
        { 400, """{"error":{"code":"subscription_sharing_unsupported_capability","param":"tools"}}""", TakeState.Failed },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task Each_error_reads_as_its_take_state(int status, string body, TakeState expected)
    {
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => Ask(new FakeApi(Status(status, body, retryAfter: 12))));
        Assert.Equal(expected, e.Kind);
        if (expected == TakeState.RateLimited) Assert.Equal(TimeSpan.FromSeconds(12), e.RetryAfter);
        if (expected == TakeState.UsedUp) Assert.Null(e.RetryAfter); // no reset time, no retry
    }

    [Fact]
    public async Task A_limit_inside_the_stream_is_used_up_too()
    {
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => Ask(new FakeApi(Stream(
            """{"type":"response.failed","response":{"error":{"code":"subscription_sharing_usage_limit_exceeded"}}}"""))));
        Assert.Equal(TakeState.UsedUp, e.Kind);
    }

    [Fact]
    public async Task No_listed_model_fails_the_take()
    {
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => Ask(new FakeApi(Stream(), """{"models":[{"slug":"x","visibility":"hide"}]}""")));
        Assert.Equal(TakeState.Failed, e.Kind);
    }

    [Fact]
    public async Task The_sign_in_check_says_not_eligible_and_lets_a_spent_plan_through()
    {
        var notEligible = new FakeApi(Status(403, """{"error":{"code":"subscription_sharing_user_not_eligible"}}"""));
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => ChatGptCoach.CheckPlanAsync(new HttpClient(notEligible), "at", "mika.flips@gmail.com", default));
        Assert.Equal((ChatGptState.NotEligible, "mika.flips@gmail.com"), (e.State, e.Email));

        var refused = new FakeApi(Status(401, """{"error":{"code":"subscription_sharing_invalid_user"}}"""));
        Assert.Equal(ChatGptState.Failed, (await Assert.ThrowsAsync<ChatGptSignInException>(() => ChatGptCoach.CheckPlanAsync(new HttpClient(refused), "at", "m", default))).State);

        await ChatGptCoach.CheckPlanAsync(new HttpClient(new FakeApi(Status(429, """{"error":{"code":"subscription_sharing_usage_limit_exceeded"}}"""))), "at", "m", default);
        await ChatGptCoach.CheckPlanAsync(new HttpClient(new FakeApi(Stream("""{"type":"response.completed"}"""))), "at", "m", default);
    }
}
