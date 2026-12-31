using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using Microsoft.Copilot;

namespace CouchDebrief.Tests;

/// <summary>Attempts to break streamed answers (issue #125): odd text, odd bytes and servers that hang. A local socket stands in for the AI.</summary>
[Collection(HeadlessUi.Name)]
public class StreamBreakTests
{
    // ---- The text ----

    static readonly string[] Letters = ["a", "ż", "z\u0307", "ę", "e\u0328", "ó", "o\u0301", "Ź", "Z\u0301", "e\u0328\u0301", "ł", "7"];
    static readonly string[] Signs = ["👨\u200d👩\u200d👧\u200d👦", "👍🏽", "🇵🇱", "🏳\ufe0f\u200d🌈", "1\ufe0f\u20e3", "😀"];
    static readonly string[] Marks = [",", ";", ":", ".", "!", "\"", "“", "”", "„", "'", "…", "-"];
    static readonly string[] Gaps = [" ", " ", " ", "  ", "\n", "\r\n", "\n\n", "\t", "\u00a0", " \u2028"];

    static string Reply(Random r, bool gaps, int length)
    {
        T Any<T>(T[] of) => of[r.Next(of.Length)];
        var s = new StringBuilder();
        if (r.Next(3) == 0) s.Append(Any(["\"", "“", "'", " \"", "\"'"]));
        while (s.Length < length)
        {
            for (var n = r.Next(1, 9); n > 0; n--) s.Append(Any(Letters));
            if (r.Next(6) == 0) s.Append(Any(Signs));
            if (r.Next(4) == 0) s.Append(Any(Marks));
            if (r.Next(9) == 0) s.Append(Any(Marks));
            if (gaps) s.Append(Any(Gaps));
        }
        if (r.Next(3) == 0) s.Append(Any(["\"", "”", "'", ".\"", "\"\n", ",”"]));
        return s.ToString();
    }

    static void Grows(string reply, int max)
    {
        var final = CoachPrompt.Clean(reply, max);
        var body = final.Length == 0 ? "" : reply.Length > 0 && final[^1] == '…' ? final[..^1] : final;
        var last = "";
        for (var cut = 0; cut <= reply.Length; cut++)
        {
            var shown = CoachPrompt.SoFar(reply[..cut], max);
            string Where() => $"cut {cut}, max {max}: «{last}» «{shown}» «{final}» of {JsonSerializer.Serialize(reply)}";
            Assert.True(shown.StartsWith(last, StringComparison.Ordinal), Where());
            Assert.True(final.StartsWith(shown, StringComparison.Ordinal), Where());
            Assert.True(shown.Length <= max && shown == shown.Normalize() && shown.Trim() == shown, Where());
            // Whole words: what follows in the end is a space, the end, or a mark that an end loses.
            Assert.True(shown.Length == 0 || shown.Length >= body.Length || !char.IsLetterOrDigit(body[shown.Length]) && char.GetUnicodeCategory(body[shown.Length]) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format or UnicodeCategory.Surrogate), Where());
            last = shown;
        }
    }

    [Fact]
    public void Odd_replies_only_ever_grow()
    {
        var r = new Random(2026);
        for (var n = 0; n < 4000; n++) Grows(Reply(r, gaps: n % 8 != 0, r.Next(1, 90)), r.Next(3, 80));
    }

    /// <summary>At the real limits: one less, exactly, and one more than fits, with every kind of ending.</summary>
    [Theory, InlineData(CoachPrompt.MaxTake), InlineData(CoachPrompt.MaxAnswer)]
    public void A_reply_at_the_limit_only_ever_grows(int max)
    {
        var r = new Random(max);
        for (var n = 0; n < 60; n++)
            for (var length = max - 2; length <= max + 2; length++)
                foreach (var end in new[] { "a", " a", ",", ", b", "\"", "ż", "👍", " 👍 " })
                {
                    var text = string.Join(' ', Reply(r, gaps: n % 6 != 0, 3 * max).Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    text = text[..(length - end.Length)];
                    if (char.IsHighSurrogate(text[^1])) text = text[..^1] + "a";
                    Grows(text + end, max);
                }
    }

    // ---- The bytes ----

    /// <summary>Gives its bytes in parts of the given sizes, the last one over and over.</summary>
    sealed class Parts(byte[] bytes, params int[] sizes) : Stream
    {
        int _at, _n;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Yield();
            var n = Math.Min(Math.Min(sizes[Math.Min(_n++, sizes.Length - 1)], bytes.Length - _at), buffer.Length);
            bytes.AsMemory(_at, n).CopyTo(buffer);
            _at += n;
            return n;
        }
        public override Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) => ReadAsync(b.AsMemory(o, c), ct).AsTask();
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException();
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    sealed class Answers(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked++; return Task.FromResult(answer()); }
    }

    static readonly Settings Key = new() { AiBaseUrl = "https://break.test/v1", AiModel = "m", AiKeyProtected = "x" };
    static readonly RocketLeagueMetrics Game = DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false);

    static async Task<(string? Take, CoachTakeException? Error, List<string> SoFar, int Asked)> Ask(Func<HttpResponseMessage> answer)
    {
        var (soFar, server) = (new List<string>(), new Answers(answer));
        using var http = new HttpClient(server);
        try { return (await CoachClient.AskAsync(http, Key, "sk", Game, default, soFar: soFar.Add), null, soFar, server.Asked); }
        catch (CoachTakeException e) { return (null, e, soFar, server.Asked); }
    }
    static HttpResponseMessage Http(string body, string? type, HttpStatusCode status = HttpStatusCode.OK, params int[] sizes)
    {
        var r = new HttpResponseMessage(status) { Content = new StreamContent(new Parts(Encoding.UTF8.GetBytes(body), sizes.Length == 0 ? [4096] : sizes)) };
        if (type is not null) r.Content.Headers.ContentType = new(type);
        return r;
    }

    const string Full = "\ufeff: hello\r\n\r\nevent: message\r\nid: 1\r\ndata: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":null},\"finish_reason\":null}]}\r\n\r\n"
        + "data:{\"choices\":[{\"delta\":{\"content\":\"Zażółć \"}}]}\r\n\r\n: keep-alive\r\n\r\ndata: {\"choices\":[]}\r\n\r\n"
        + "data: {\"choices\":[{\"delta\":{\"content\":\"gęślą 👨\u200d👩\u200d👧 \"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"jaźń\"},\"finish_reason\":\"stop\"}]}\r\n\r\n"
        + "data: {\"choices\":[],\"usage\":{\"total_tokens\":9}}\r\n\r\ndata: [DONE]\r\n\r\n";

    [Fact]
    public async Task A_stream_cut_at_any_byte_reads_the_same()
    {
        string[] pieces = ["Zażółć ", "Zażółć gęślą 👨\u200d👩\u200d👧 ", "Zażółć gęślą 👨\u200d👩\u200d👧 jaźń"];
        for (var cut = 1; cut < Encoding.UTF8.GetByteCount(Full); cut++)
        {
            var (take, _, soFar, _) = await Ask(() => Http(Full, "text/event-stream", sizes: [cut, 100000]));
            Assert.Equal("Zażółć gęślą 👨\u200d👩\u200d👧 jaźń", take);
            Assert.Equal(pieces, soFar);
        }
        Assert.Equal(pieces, (await Ask(() => Http(Full, "text/event-stream", sizes: 1))).SoFar);
    }

    static string Words(string then) => "data: {\"choices\":[{\"delta\":{\"content\":\"Sit back \"}}]}\n\n" + then;

    [Theory]
    [InlineData("data: {\"error\":{\"message\":\"x\",\"code\":429}}\n\n", TakeState.RateLimited)]
    [InlineData("data: {\"error\":{\"message\":\"x\",\"code\":401},\"choices\":[{\"delta\":{\"content\":\"\"},\"finish_reason\":\"error\"}]}\n\n", TakeState.BadKey)]
    [InlineData("data: {\"error\":\"broken\"}\n\n", TakeState.Failed)]
    [InlineData("event: error\ndata: {\"message\":\"overloaded\"}\n\n", TakeState.Failed)]
    [InlineData("data: {\"choices\":[{\"delta\":{\"content\":\"and\"},\"finish_rea", TakeState.Failed)]
    public async Task Words_and_then_no_end_is_no_take(string then, TakeState kind)
    {
        var (take, error, soFar, asked) = await Ask(() => Http(Words(then), "text/event-stream"));
        Assert.Equal((null, kind, "Sit back ", 1), (take, error?.Kind, soFar[0], asked));
    }

    [Theory, InlineData(HttpStatusCode.Unauthorized, TakeState.BadKey), InlineData(HttpStatusCode.TooManyRequests, TakeState.RateLimited), InlineData(HttpStatusCode.ServiceUnavailable, TakeState.Failed)]
    public async Task An_error_before_the_stream_keeps_its_kind_and_is_not_asked_again(HttpStatusCode status, TakeState kind)
    {
        var (_, error, soFar, asked) = await Ask(() => Http("""{"error":{"message":"stream"}}""", "application/json", status));
        Assert.Equal((kind, 0, 1), (error?.Kind, soFar.Count, asked));
    }

    // ---- A server that hangs ----

    /// <summary>Answers one request with an open stream, and knows when the other side hangs up.</summary>
    sealed class Hanging : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        readonly TaskCompletionSource<NetworkStream> _open = new();
        public readonly TaskCompletionSource Closed = new();
        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/v1";

        public Hanging(bool headers) { _listener.Start(); _ = Serve(headers); }
        async Task Serve(bool headers)
        {
            using var client = await _listener.AcceptTcpClientAsync();
            var (stream, buffer, seen) = (client.GetStream(), new byte[65536], "");
            while (!seen.Contains("\"stream\":true")) seen += Encoding.UTF8.GetString(buffer, 0, await stream.ReadAsync(buffer));
            if (headers) await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"u8.ToArray());
            _open.SetResult(stream);
            try { while (await stream.ReadAsync(buffer) > 0) { } } catch (IOException) { }
            Closed.TrySetResult();
        }
        public async Task Send(string text)
        {
            var body = Encoding.UTF8.GetBytes(text);
            await (await _open.Task).WriteAsync((byte[])[.. Encoding.ASCII.GetBytes($"{body.Length:x}\r\n"), .. body, .. "\r\n"u8]);
        }
        public void Dispose() => _listener.Stop();
    }

    static void Until(Func<bool> done, string what)
    {
        var end = Environment.TickCount64 + 10_000;
        while (!done()) { Assert.True(Environment.TickCount64 < end, what); Dispatcher.UIThread.RunJobs(); Thread.Sleep(2); }
    }

    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, false)]
    public Task Silence_ends_a_hanging_connection_and_closes_it(bool headers, bool words) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var server = new Hanging(headers);
        using var http = new HttpClient();
        var settings = Key with { AiBaseUrl = server.Url };
        var vm = AskFixture.Vm(settings: settings, timeout: TimeSpan.FromSeconds(0.6), pump: () => Dispatcher.UIThread.RunJobs());
        vm.AskQuestion = (q, earlier, soFar, ct) => CoachClient.AskQuestionAsync(http, settings, "sk", vm.Facts(), earlier, q, ct, soFar: soFar);
        vm.Question = "Why?"; vm.SendQuestionCommand.Execute(null);
        var bubble = vm.Talk.OfType<TalkAnswer>().Last();
        if (words)
        {
            _ = server.Send(Words(""));
            Until(() => bubble.Text == "Sit back", "no words");
            // Comments keep the connection, not the answer: they do not count as a piece.
            for (var i = 0; i < 3; i++) _ = server.Send(": ping\n\n");
        }
        Until(() => vm.Turn!.Problem, "the silence never ended");
        Assert.Equal((TakeState.Timeout, words ? "Sit back" : ""), (vm.Turn!.State, bubble.Text));
        if (words) Assert.Equal("The rest of the answer never came.", bubble.Note);
        Until(() => server.Closed.Task.IsCompleted, "the connection is still open");
    }, CancellationToken.None);

    /// <summary>Headers and then only space, so nobody knows yet what the body is: the silence counts all the same.</summary>
    [Fact]
    public Task Silence_ends_a_body_that_never_begins() => ScreenshotTests.Session.Dispatch(() =>
    {
        using var server = new Hanging(headers: true);
        using var http = new HttpClient();
        var settings = Key with { AiBaseUrl = server.Url };
        var vm = AskFixture.Vm(settings: settings, timeout: TimeSpan.FromSeconds(0.6), pump: () => Dispatcher.UIThread.RunJobs());
        vm.AskQuestion = (q, earlier, soFar, ct) => CoachClient.AskQuestionAsync(http, settings, "sk", vm.Facts(), earlier, q, ct, soFar: soFar);
        vm.Question = "Why?"; vm.SendQuestionCommand.Execute(null);
        for (var i = 0; i < 3; i++) _ = server.Send(" \n");
        Until(() => vm.Turn!.Problem, "the silence never ended");
        Assert.Equal(TakeState.Timeout, vm.Turn!.State);
        Until(() => server.Closed.Task.IsCompleted, "the connection is still open");
    }, CancellationToken.None);

    // ---- Copilot's events, as its SDK reads them ----

    [Fact]
    public void Copilots_pieces_name_their_message_and_reasoning_is_another_event()
    {
        static SessionEvent Read(string type, string data) => SessionEvent.FromJson(
            $$"""{"id":"11111111-1111-1111-1111-111111111111","timestamp":"2026-12-31T00:00:00Z","parentId":null,"ephemeral":true,"type":"{{type}}","data":{{data}}}""");
        var soFar = new List<string>();
        var hear = CopilotCoach.Pieces(soFar.Add);
        foreach (var e in new[] { Read("assistant.reasoning_delta", """{"reasoningId":"r","deltaContent":"Let me think"}"""), Read("assistant.message_delta", """{"messageId":"m","deltaContent":"Sit "}"""),
                                  Read("assistant.message_delta", """{"messageId":"m","deltaContent":"back."}""") })
            if (e is AssistantMessageDeltaEvent d) hear(d.Data.MessageId, d.Data.DeltaContent);
        var whole = Assert.IsType<AssistantMessageEvent>(Read("assistant.message", """{"messageId":"m","content":"Sit back."}"""));
        Assert.Equal(["Sit ", "Sit back."], soFar);
        Assert.Equal((whole.Data.Content, whole.Data.MessageId), (soFar[^1], "m"));
    }
}
