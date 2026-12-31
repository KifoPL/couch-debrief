using System.Collections.Concurrent;
using System.IO.Pipelines;
using Microsoft.Copilot;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>A reply that comes in pieces, from each kind of AI connection (issue #125). Nothing here calls a real one.</summary>
public class StreamSourceTests
{
    static readonly Settings Configured = new() { AiBaseUrl = "https://ai.test/v1", AiModel = "some/model", AiKeyProtected = "x" };
    static readonly RocketLeague.RocketLeagueMetrics Game = DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false);

    sealed class Endpoint(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public readonly List<JsonNode> Sent = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get) return new(HttpStatusCode.OK) { Content = new StringContent("""{"models":[{"slug":"m","visibility":"list"}]}""") };
            Sent.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
            return answers[Sent.Count - 1]();
        }
    }

    static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    static Func<HttpResponseMessage> Events(params string[] data) => () => new(HttpStatusCode.OK)
    {
        Content = new StringContent(string.Concat(data.Select(d => d.StartsWith(':') ? d + "\n\n" : $"data: {d}\n\n")), Encoding.UTF8, "text/event-stream"),
    };
    static string Piece(string text, string? finish = null) => JsonSerializer.Serialize(new { choices = new[] { new { index = 0, delta = new { content = text }, finish_reason = finish } } });

    static Task<(string? Take, TakeState? Error, List<string> SoFar, Endpoint Sent)> Take(params Func<HttpResponseMessage>[] answers) => Take(Configured, answers);
    static async Task<(string? Take, TakeState? Error, List<string> SoFar, Endpoint Sent)> Take(Settings settings, params Func<HttpResponseMessage>[] answers)
    {
        var (endpoint, soFar) = (new Endpoint(answers), new List<string>());
        using var http = new HttpClient(endpoint);
        try { return (await CoachClient.AskAsync(http, settings, "sk", Game, default, soFar: soFar.Add), null, soFar, endpoint); }
        catch (CoachTakeException e) { return (null, e.Kind, soFar, endpoint); }
    }

    [Fact]
    public async Task A_key_streams_and_only_the_answers_text_counts()
    {
        var (take, _, soFar, sent) = await Take(Events(": OPENROUTER PROCESSING",
            """{"choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":null}]}""",
            """{"choices":[{"index":0,"delta":{"reasoning":"Let me think","reasoning_content":"hm","content":null},"finish_reason":null}]}""",
            Piece("\"Sit"), Piece(" back."), """{"choices":[],"usage":{"total_tokens":9},"error":null}""", """{"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""", "[DONE]"));
        Assert.Equal("Sit back.", take);
        Assert.Equal(["\"Sit", "\"Sit back."], soFar);
        Assert.True((bool)Assert.Single(sent.Sent)["stream"]!);
    }

    [Fact]
    public async Task Without_someone_to_show_it_to_nothing_is_streamed()
    {
        var endpoint = new Endpoint(() => Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Good."}}]}"""));
        using var http = new HttpClient(endpoint);
        Assert.Equal("Good.", await CoachClient.AskAsync(http, Configured, "sk", Game, default));
        Assert.Null(endpoint.Sent[0]["stream"]);
    }

    public static TheoryData<string[], string?> Ends => new()
    {
        { [Piece("Sit back."), "[DONE]"], "Sit back." },
        { [Piece("Sit back.", "stop")], "Sit back." }, // no [DONE]
        { [Piece("Sit back.", "length")], "Sit back." }, // cut by the token limit: shown, as when it is not streamed
        { [Piece("Sit back.", "")], null }, // a local server's empty reason is none
        { [Piece("Sit back.")], null },
        { [Piece("Sit"), """{"choices":[{"delta":{"content":""},"finish_reason":"error"}]}"""], null },
        { [Piece("Sit"), """{"error":{"message":"overloaded"}}"""], null },
        { [Piece("Sit"), "{oops"], null },
        { ["[DONE]"], null }, // an empty reply
        { [], null },
    };

    [Theory, MemberData(nameof(Ends))]
    public async Task Only_a_finished_stream_is_a_take(string[] events, string? expected)
    {
        var (take, error, _, sent) = await Take(Events(events));
        Assert.Equal((expected, expected is null ? TakeState.Failed : null), (take, error));
        Assert.Single(sent.Sent);
    }

    [Theory, InlineData("401", TakeState.BadKey), InlineData("\"429\"", TakeState.RateLimited), InlineData("502", TakeState.Failed), InlineData("\"server_error\"", TakeState.Failed)]
    public async Task An_error_in_the_stream_keeps_its_kind(string code, TakeState kind) =>
        Assert.Equal(kind, (await Take(Events(Piece("Sit"), $$$"""{"error":{"code":{{{code}}},"message":"no"}}"""))).Error);

    [Fact]
    public async Task An_endpoint_that_answers_whole_is_read_as_before()
    {
        var (take, _, soFar, _) = await Take(() => Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Sit back."}}]}"""));
        Assert.Equal("Sit back.", take);
        Assert.Empty(soFar);
    }

    const string NotVerified = """{"error":{"message":"Your organization must be verified to stream this model.","type":"invalid_request_error","param":"stream","code":"unsupported_value"}}""";

    [Fact]
    public async Task A_model_that_may_not_stream_is_asked_once_more_without()
    {
        var (take, _, soFar, sent) = await Take(Configured with { AiModel = "once" }, () => Json(HttpStatusCode.BadRequest, NotVerified), () => Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Sit back."}}]}"""));
        Assert.Equal("Sit back.", take);
        Assert.Empty(soFar);
        Assert.Equal([true, false], sent.Sent.Select(b => b["stream"] is not null));
        sent.Sent[0].AsObject().Remove("stream");
        Assert.True(JsonNode.DeepEquals(sent.Sent[0], sent.Sent[1]));

        Assert.Equal(2, (await Take(() => Json(HttpStatusCode.BadRequest, NotVerified), () => Json(HttpStatusCode.BadRequest, NotVerified))).Sent.Sent.Count); // never a third
    }

    [Fact]
    public async Task A_refusal_is_remembered_for_that_endpoint_model_and_key()
    {
        Func<HttpResponseMessage> refuses = () => Json(HttpStatusCode.BadRequest, NotVerified), whole = () => Json(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Sit back."}}]}""");
        var streams = Events(Piece("Sit back.", "stop"));
        var endpoint = new Endpoint(refuses, whole, whole, whole, streams, streams, streams, whole, refuses, refuses, streams);
        using var http = new HttpClient(endpoint);
        async Task<string> Asks(Settings s, string key = "sk")
        {
            var from = endpoint.Sent.Count;
            try { Assert.Equal("Sit back.", await CoachClient.AskAsync(http, s, key, Game, default, soFar: _ => { })); }
            catch (CoachTakeException) { }
            return string.Join(' ', endpoint.Sent.Skip(from).Select(b => b["stream"] is null ? "whole" : "stream"));
        }
        var picky = Configured with { AiModel = "picky" };
        Assert.Equal("stream whole", await Asks(picky));
        Assert.Equal("whole", await Asks(picky));
        Assert.Equal("whole", await Asks(picky with { CoachTone = CoachTone.Savage })); // not the AI's setup
        Assert.Equal("stream", await Asks(picky with { AiModel = "other" }));
        Assert.Equal("stream", await Asks(picky, "another key"));
        Assert.Equal("stream", await Asks(picky with { AiBaseUrl = "https://other.test/v1" }));
        Assert.Equal("whole", await Asks(picky));

        var broken = picky with { AiModel = "broken" };
        Assert.Equal("stream whole", await Asks(broken)); // refused either way: streaming was not the reason
        Assert.Equal("stream", await Asks(broken));
    }

    [Theory]
    [InlineData("""[{"error":{"code":400,"status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}],"message":"cannot stream"}}]""", TakeState.BadKey)]
    [InlineData("""{"error":{"message":"Unsupported parameter: temperature"}}""", TakeState.Failed)]
    [InlineData("""{"error":{"message":"The upstream provider said no"}}""", TakeState.Failed)]
    public async Task Any_other_400_is_not_asked_again(string body, TakeState kind)
    {
        var (_, error, _, sent) = await Take(() => Json(HttpStatusCode.BadRequest, body));
        Assert.Equal(kind, error);
        Assert.Single(sent.Sent);
    }

    [Fact]
    public async Task A_rate_limit_keeps_its_wait_while_streaming()
    {
        var limited = Json(HttpStatusCode.TooManyRequests, "{}");
        limited.Headers.RetryAfter = new(TimeSpan.FromSeconds(7));
        using var http = new HttpClient(new Endpoint(() => limited));
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => CoachClient.AskAsync(http, Configured, "sk", Game, default, soFar: _ => { }));
        Assert.Equal((TakeState.RateLimited, TimeSpan.FromSeconds(7)), (e.Kind, e.RetryAfter));
    }

    /// <summary>The pieces are there before the reply is over, on the key's stream and on ChatGPT's.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_piece_is_passed_on_when_it_arrives(bool chatGpt)
    {
        var pipe = new Pipe();
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
        response.Content.Headers.ContentType = new("text/event-stream");
        using var http = new HttpClient(new Endpoint(() => response));
        var soFar = new ConcurrentQueue<string>();
        async Task Send(string data) => await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(data));
        string Delta(string t) => chatGpt ? $$"""{"type":"response.output_text.delta","delta":"{{t}}"}""" : Piece(t);
        var take = CoachClient.AskAsync(http, Configured with { UseChatGpt = chatGpt }, "sk", Game, default, soFar: soFar.Enqueue,
            chatGpt: (s, u, f, ct) => ChatGptCoach.AskAsync(http, "at", s, u, ct, f));

        await Send($"data: {Delta("Żó")}\n\n");
        Assert.True(SpinWait.SpinUntil(() => soFar.Count == 1, 5000));
        var next = Encoding.UTF8.GetBytes($"data: {Delta("łć")}\n\n".Replace("\\u0142", "ł").Replace("\\u0107", "ć"));
        await pipe.Writer.WriteAsync(next.AsMemory(0, next.Length - 9)); // an event cut in two, wherever that is
        await Task.Delay(30);
        Assert.Single(soFar);
        Assert.False(take.IsCompleted);
        await pipe.Writer.WriteAsync(next.AsMemory(next.Length - 9));
        Assert.True(SpinWait.SpinUntil(() => soFar.Count == 2, 5000));
        Assert.Equal(["Żó", "Żółć"], soFar);
        await Send(chatGpt ? "data: {\"type\":\"response.completed\"}\n\n" : "data: [DONE]\n\n");
        Assert.Equal("Żółć", await take.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_stop_in_the_middle_ends_the_reading()
    {
        var pipe = new Pipe();
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
        response.Content.Headers.ContentType = new("text/event-stream");
        using var http = new HttpClient(new Endpoint(() => response));
        using var stop = new CancellationTokenSource();
        var take = CoachClient.AskAsync(http, Configured, "sk", Game, stop.Token, soFar: _ => stop.Cancel());
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes($"data: {Piece("Sit")}\n\n"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => take.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // ---- GitHub Copilot ----

    sealed class Chat : ICopilotChat
    {
        public bool? Streamed;
        public Task<string?> LoginAsync(CancellationToken ct) => Task.FromResult<string?>("example-player");
        public Task<string?> AskAsync(string system, string prompt, Action<string>? soFar, CancellationToken ct)
        {
            Streamed = soFar is not null;
            soFar?.Invoke("Sit ");
            return Task.FromResult<string?>("Sit back.");
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Copilot_streams_a_take_and_not_the_check_after_sign_in()
    {
        var (chat, soFar) = (new Chat(), new List<string>());
        using var http = new HttpClient();
        Assert.Equal("Sit back.", await CoachClient.AskAsync(http, Configured with { UseCopilot = true }, null, Game, default, soFar: soFar.Add,
            copilot: (s, u, f, ct) => CopilotCoach.AskAsync(new("t"), s, u, ct, (_, _) => Task.FromResult<ICopilotChat>(chat), f)));
        Assert.Equal((true, "Sit "), (chat.Streamed, Assert.Single(soFar)));
        await CopilotCoach.CheckPlanAsync(new("t"), default, (_, _) => Task.FromResult<ICopilotChat>(chat));
        Assert.False(chat.Streamed);
    }

    [Fact]
    public void Another_message_from_Copilot_starts_the_text_again()
    {
        var soFar = new List<string>();
        var hear = CopilotCoach.Pieces(soFar.Add);
        hear("a", "One "); hear("a", null); hear("a", "two"); hear("b", "Three");
        Assert.Equal(["One ", "One two", "Three"], soFar);
    }

    static SessionEvent Event(string type, string data, string? agent = null) => SessionEvent.FromJson(
        $$"""{"id":"11111111-1111-1111-1111-111111111111","timestamp":"2026-12-31T00:00:00Z","parentId":null,"ephemeral":true,{{(agent is null ? "" : $"\"agentId\":\"{agent}\",")}}"type":"{{type}}","data":{{data}}}""");
    static string Fused(string? fusion) => fusion is null ? "" : ",\"fusion\":{\"fusionId\":\"f\",\"turnId\":\"1\",\"phaseId\":\"p\",\"phaseKind\":\"k\",\"pattern\":\"x\",\"policy\":\"x\",\"role\":\"r\",\"conversationScope\":\"root\",\"sourceModel\":\"m\",\"syntheticModel\":\"s\""
        + (fusion.Length > 0 ? $",\"commitId\":\"{fusion}\"" : "") + "}";
    static SessionEvent Start(string id, string? phase = "response", string? agent = null, string? fusion = null) =>
        Event("assistant.message_start", $"{{\"messageId\":\"{id}\"{(phase is null ? "" : $",\"phase\":\"{phase}\"")}{Fused(fusion)}}}", agent);
    static SessionEvent Delta(string id, string text, string? agent = null, string? fusion = null) =>
        Event("assistant.message_delta", $"{{\"messageId\":\"{id}\",\"deltaContent\":\"{text}\"{Fused(fusion)}}}", agent);
    static List<string> Heard(params SessionEvent[] events)
    {
        var soFar = new List<string>();
        var hear = CopilotCoach.OnlyTheAnswer(CopilotCoach.Pieces(soFar.Add));
        foreach (var e in events) hear(e);
        return soFar;
    }

    [Fact]
    public void Copilot_does_not_show_what_is_surely_not_the_answer()
    {
        Assert.Equal(["Sit ", "Sit back."], Heard(Start("m"), Delta("m", "Sit "), Delta("m", "back.")));
        Assert.Equal(["Sit "], Heard(Start("m", fusion: "c"), Delta("m", "Sit ", fusion: "c"))); // committed
        Assert.Equal(["Sit "], Heard(Start("m", phase: null), Delta("m", "Sit "))); // a model without phases
        Assert.Equal(["Sit "], Heard(Delta("m", "Sit "))); // no start: no phase either
        Assert.Empty(Heard(Start("m", phase: "thinking"), Delta("m", "Hm ")));
        Assert.Empty(Heard(Start("m", phase: "new"), Delta("m", "Hm ")));
        Assert.Empty(Heard(Start("m", agent: "a"), Delta("m", "Hm ", agent: "a")));
        Assert.Empty(Heard(Start("m", fusion: ""), Delta("m", "Hm ", fusion: "")));
        Assert.Empty(Heard(Start("m"), Delta("m", "Hm ", fusion: ""), Delta("m", "back."))); // no text with a hole
        Assert.Equal(["Sit ", "Sit back."], Heard(Start("m"), Delta("m", "Sit "), Start("s", agent: "a"), Delta("s", "Hm ", agent: "a"), Delta("m", "back."))); // a sub-agent in between
    }

    [Fact]
    public void A_later_answer_of_Copilot_replaces_the_earlier_one()
    {
        Assert.Equal(["One ", "Two "], Heard(Start("a"), Delta("a", "One "), Start("t", phase: "thinking"), Delta("t", "Hm "), Start("b"), Delta("b", "Two ")));
        Assert.Equal(["One ", "Two "], Heard(Start("a"), Delta("a", "One "), Start("a"), Delta("a", "Two "))); // the same message, from the start
    }

    /// <summary>Two messages at the same time: what is known to be no answer stays hidden, also when its pieces come after the next message started.</summary>
    [Fact]
    public void Copilots_hidden_message_stays_hidden_when_messages_mix()
    {
        Assert.Equal(["Sit "], Heard(Start("t", phase: "thinking"), Start("m"), Delta("t", "Hm "), Delta("m", "Sit ")));
        Assert.Equal(["Sit ", "Sit back."], Heard(Start("t", phase: "thinking"), Start("m"), Delta("m", "Sit "), Delta("t", "Hm "), Delta("m", "back.")));
        Assert.Equal(["Sit "], Heard(Start("a", fusion: ""), Start("b", fusion: ""), Delta("a", "Hm "), Delta("b", "Hm "), Start("m", fusion: "c"), Delta("m", "Sit ", fusion: "c")));
    }

    [Fact]
    public void Copilots_text_without_an_id_stays_hidden_with_its_message()
    {
        static SessionEvent NoId(string type, string more) => Event(type, "{\"messageId\":null," + more + "}");
        var hidden = NoId("assistant.message_start", "\"phase\":\"thinking\"");
        var text = NoId("assistant.message_delta", "\"deltaContent\":\"Hm \"");
        Assert.Empty(Heard(hidden, text));
        Assert.Equal(["Sit "], Heard(hidden, Start("m"), text, Delta("m", "Sit ")));
        Assert.Equal(["Hm "], Heard(hidden, NoId("assistant.message_start", "\"phase\":\"response\""), text)); // the next one without an id is the answer
        Assert.Equal(["Hm "], Heard(text));
    }

    [Fact]
    public void Copilots_error_without_data_is_still_an_error()
    {
        var error = CopilotCoach.ErrorOf(Assert.IsType<SessionErrorEvent>(Event("session.error", "null")));
        Assert.Equal(TakeState.Failed, CopilotCoach.Classify(error.ErrorType, error.ErrorCode, error.RetryAfterSeconds, error.Message).Kind);
    }

    /// <summary>Whatever the runtime leaves out: an event that the SDK can read never throws in the handler.</summary>
    [Fact]
    public void Copilots_odd_events_never_throw()
    {
        string[] data = ["null", "{}", """{"messageId":null}""", """{"messageId":null,"phase":"thinking"}""", """{"messageId":null,"deltaContent":null}""", """{"messageId":"m","deltaContent":null}""",
            """{"messageId":"m","deltaContent":"Sit ","fusion":null}""", """{"messageId":"","phase":"","deltaContent":""}""", """{"messageId":"m","deltaContent":"Sit ","new":[1]}"""];
        var hear = CopilotCoach.OnlyTheAnswer(CopilotCoach.Pieces(_ => { }));
        var read = 0;
        foreach (var type in new[] { "assistant.message_start", "assistant.message_delta", "assistant.message", "assistant.something_new" })
            foreach (var d in data)
            {
                SessionEvent e;
                try { e = Event(type, d); } catch (JsonException) { continue; }
                read++;
                hear(e);
            }
        Assert.True(read > 8, $"only {read} could be read");
    }

    /// <summary>A byte order mark, space and blank lines before either kind of reply; what a proxy says instead of the AI is no take.</summary>
    [Theory, InlineData(null), InlineData("application/json"), InlineData("text/event-stream")]
    public async Task What_comes_before_or_instead_of_a_reply(string? type)
    {
        foreach (var before in new[] { "\ufeff", "\n\n\n", " \t\r\n" })
        {
            var (take, error, _, _) = await Take(Typed(type, before + """{"choices":[{"message":{"content":"Sit back."}}]}"""));
            Assert.Equal((before, "Sit back.", null), (before, take, error));
        }
        foreach (var before in new[] { "\ufeff: hello\n\n", ": OPENROUTER PROCESSING\n\n", "\n\n: a\n: b\n", "event: message\n", "id: 1\nretry: 5\n" })
        {
            var (take, error, soFar, _) = await Take(Typed(type, before + $"data: {Piece("Sit back.", "stop")}\n\n"));
            Assert.Equal((before, "Sit back.", null, 1), (before, take, error, soFar.Count));
        }
        foreach (var body in new[] { "<html><body>Sign in to the Wi-Fi\ndata: free\n\n</body></html>", "<!DOCTYPE html>\n<p>401 rate_limit_exceeded</p>", "\ufeff", "  \n\n", "[]", "{}", "{\"error\":{\"code\":401}}", "null", "OK" })
        {
            var http = new HttpClient(new Endpoint(Typed(type, body)));
            var soFar = new List<string>();
            await Assert.ThrowsAnyAsync<Exception>(() => CoachClient.AskAsync(http, Configured, "sk", Game, default, soFar: soFar.Add));
            Assert.Empty(soFar);
        }
    }

    /// <summary>Only an error object is an error: the same words in an answer are the answer.</summary>
    [Fact]
    public async Task An_answer_about_errors_is_an_answer()
    {
        const string words = "error 401 invalid_api_key rate_limit_exceeded {\"error\":{\"code\":429}} data: [DONE] ok";
        var (take, error, soFar, _) = await Take(Events(Piece(words[..30]), Piece(words[30..]), "[DONE]"));
        Assert.Equal((words, null, 2), (take, error, soFar.Count));
        (take, error, _, _) = await Take(Events($$"""{"choices":[{"delta":{"content":"Fine."},"finish_reason":"stop"}],"error":null,"code":401,"type":"rate_limit_error"}"""));
        Assert.Equal(("Fine.", null), (take, error));
    }

    static Func<HttpResponseMessage> Typed(string? type, string body) => () =>
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        if (type is not null) content.Headers.TryAddWithoutValidation("Content-Type", type);
        return new(HttpStatusCode.OK) { Content = content };
    };

    [Theory, InlineData(null), InlineData("text/plain"), InlineData("application/json"), InlineData("text/event-stream"), InlineData("nonsense")]
    public async Task The_body_says_what_it_is_and_not_the_header(string? type)
    {
        foreach (var before in new[] { "", "\ufeff", "\r\n  " })
        {
            var (take, error, soFar, _) = await Take(Typed(type, before.Replace("\ufeff", "") + """{"choices":[{"message":{"content":"Sit back."}}]}"""));
            Assert.Equal(("Sit back.", null, 0), (take, error, soFar.Count));
            (take, error, soFar, _) = await Take(Typed(type, before.TrimEnd(' ') + $"data: {Piece("Sit ")}\n\ndata: {Piece("back.", "stop")}\n\n"));
            Assert.Equal(("Sit back.", null), (take, error));
            Assert.Equal(["Sit ", "Sit back."], soFar);
        }
        Assert.Equal(TakeState.Failed, (await Take(Typed(type, ""))).Error);
    }

    [Theory]
    [InlineData("{\"code\":\"invalid_api_key\",\"type\":\"invalid_request_error\"}", TakeState.BadKey)]
    [InlineData("{\"type\":\"authentication_error\"}", TakeState.BadKey)]
    [InlineData("{\"type\":\"permission_error\"}", TakeState.BadKey)]
    [InlineData("{\"status\":\"UNAUTHENTICATED\"}", TakeState.BadKey)]
    [InlineData("{\"code\":\"rate_limit_exceeded\",\"type\":\"tokens\"}", TakeState.RateLimited)]
    [InlineData("{\"code\":null,\"type\":\"insufficient_quota\"}", TakeState.RateLimited)]
    [InlineData("{\"type\":\"rate_limit_error\"}", TakeState.RateLimited)]
    [InlineData("{\"status\":\"RESOURCE_EXHAUSTED\"}", TakeState.RateLimited)]
    [InlineData("{\"type\":\"overloaded_error\"}", TakeState.Failed)]
    [InlineData("{\"code\":{\"odd\":1},\"type\":7}", TakeState.Failed)]
    [InlineData("\"rate_limit_exceeded\"", TakeState.Failed)]
    public async Task An_error_in_words_keeps_its_kind_too(string error, TakeState kind) =>
        Assert.Equal((null, kind), await Take(Events(Piece("Sit "), $"{{\"error\":{error}}}")) is var t ? (t.Take, t.Error) : default);
}
