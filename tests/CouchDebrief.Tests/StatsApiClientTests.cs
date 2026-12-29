using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The Stats API client against a fake game: a TCP server on a free local port.</summary>
public sealed class StatsApiClientTests : IDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(1); // a busy thread pool can take many seconds
    readonly TcpListener _game = new(IPAddress.Loopback, 0);
    readonly StatsApiClient _client = new() { RetryAfter = TimeSpan.FromMilliseconds(100), NoAnswerAfter = TimeSpan.FromMilliseconds(300) };
    readonly BlockingCollection<StatsApiEvent> _events = [];
    readonly BlockingCollection<StatsApiStatus> _statuses = [];
    readonly int _port;

    public StatsApiClientTests()
    {
        _game.Start();
        _port = ((IPEndPoint)_game.LocalEndpoint).Port;
        _client.EventReceived += _events.Add;
        _client.StatusChanged += _statuses.Add;
    }

    public void Dispose()
    {
        _client.Stop();
        _game.Dispose();
    }

    async Task<TcpClient> Connect()
    {
        _client.Start(_port);
        var game = await _game.AcceptTcpClientAsync().WaitAsync(Patience);
        game.NoDelay = true;
        return game;
    }

    static ValueTask Send(TcpClient game, string text) => game.GetStream().WriteAsync(Encoding.UTF8.GetBytes(text));

    StatsApiEvent Next() => _events.TryTake(out var e, Patience) ? e : throw new TimeoutException("No event came.");

    void Until(StatsApiStatus wanted)
    {
        while (_statuses.TryTake(out var s, Patience)) if (s == wanted) return;
        Assert.Fail($"The client never said {wanted}.");
    }

    static string Created(string guid) => $$$"""{"Event":"MatchCreated","Data":{"MatchGuid":"{{{guid}}}"}}""";

    [Fact]
    public async Task One_message_cut_at_every_byte_is_one_event()
    {
        using var game = await Connect();
        foreach (var b in Encoding.UTF8.GetBytes(Created("zażółć"))) // cuts characters in half too
        {
            await game.GetStream().WriteAsync(new[] { b });
            await Task.Delay(1);
        }
        await Send(game, Created("end"));
        Assert.Equal(["zażółć", "end"], [Next().MatchGuid, Next().MatchGuid]);
    }

    [Fact]
    public async Task Several_messages_in_one_read_come_in_order()
    {
        using var game = await Connect();
        await Send(game, Created("a") + "\r\n" + """{"Event":"MatchInitialized","Data":{"MatchGuid":"a"}}""" +
            """{"Event":"MatchEnded","Data":{"MatchGuid":"a","WinnerTeamNum":-1}}{"Event":"PodiumStart","Data":{"MatchGuid":"a"}}""" +
            """{"Event":"MatchDestroyed","Data":{"MatchGuid":""}}{"Event":"ReplayCreated","Data":{"MatchGuid":"b","FileName":"f","Date":"d"}}""");
        Assert.Equal(
        [
            new(StatsApiEventKind.MatchCreated, "a"), new(StatsApiEventKind.MatchInitialized, "a"), new(StatsApiEventKind.MatchEnded, "a", -1),
            new(StatsApiEventKind.PodiumStart, "a"), new(StatsApiEventKind.MatchDestroyed, ""), new(StatsApiEventKind.ReplayCreated, "b", null, "f"),
        ], Enumerable.Range(0, 6).Select(_ => Next()));
    }

    [Fact]
    public async Task Braces_and_quotes_in_a_string_do_not_split_a_message()
    {
        using var game = await Connect();
        await Send(game, """{"Event":"ReplayCreated","Data":{"MatchGuid":"a","FileName":"}{\"}\\"}}""" + Created("b"));
        Assert.Equal("}{\"}\\", Next().FileName);
        Assert.Equal("b", Next().MatchGuid);
    }

    [Theory]
    [InlineData("""{"Event":"BallHit","Data":{"MatchGuid":"x"}}""")]
    [InlineData("""{"Event":"UpdateState","Data":{"Game":{"bReplay":false}}}""")]
    [InlineData("""{"Event":"MatchCreated","Data":{}}""")]
    [InlineData("""{"Event":"MatchCreated"}""")]
    [InlineData("""{"Event":"MatchCreated","Data":null}""")]
    [InlineData("""{"Event":"MatchCreated","Data":"not json"}""")]
    [InlineData("""{"Event":"MatchCreated","Data":{"MatchGuid":7}}""")]
    [InlineData("""{"Event":"MatchEnded","Data":{"MatchGuid":"x"}}""")]
    [InlineData("""{"Event":"ReplayCreated","Data":{"MatchGuid":"x"}}""")]
    [InlineData("""{"Event":7,"Data":{}}""")]
    [InlineData("""{"Data":{"MatchGuid":"x"}}""")]
    [InlineData("{}")]
    [InlineData("{oops}")]
    [InlineData("}} \" noise ")]
    public async Task A_message_it_cannot_use_is_skipped_and_the_stream_goes_on(string message)
    {
        using var game = await Connect();
        await Send(game, message + Created("next"));
        Assert.Equal("next", Next().MatchGuid);
    }

    /// <summary>What the real game sends when a saved replay opens: a file name and a date, no match.</summary>
    [Fact]
    public void An_opened_replay_has_no_match_guid() =>
        Assert.Equal(new(StatsApiEventKind.ReplayCreated, "", FileName: "0A1B"),
            StatsApiClient.Parse("""{"Event":"ReplayCreated","Data":{"FileName":"0A1B","Date":"2026-12-29 21-10"}}"""u8));

    [Fact]
    public void Broken_text_is_no_event() =>
        Assert.Null(StatsApiClient.Parse([.. """{"Event":"MatchCreated","Data":{"MatchGuid":"""u8, (byte)'"', 0xFF, .. "\"}}"u8]));

    [Fact]
    public void Data_may_be_a_string_that_holds_the_json_and_may_come_first()
    {
        Assert.Equal(new(StatsApiEventKind.MatchEnded, "a", 1),
            StatsApiClient.Parse("""{"Data":"{\"MatchGuid\":\"a\",\"WinnerTeamNum\":1}","Event":"MatchEnded"}"""u8));
    }

    [Fact]
    public async Task A_message_that_never_ends_drops_the_connection_and_the_next_one_works()
    {
        using var game = await Connect();
        Until(StatsApiStatus.Connected);
        try { await Send(game, "{\"Event\":\"" + new string('x', StatsApiClient.MaxMessage + 1)); }
        catch (IOException) { } // the client may hang up before all of it is out
        Until(StatsApiStatus.Connecting);
        using var again = await _game.AcceptTcpClientAsync().WaitAsync(Patience);
        await Send(again, Created("fresh"));
        Assert.Equal("fresh", Next().MatchGuid);
    }

    [Fact]
    public async Task A_message_larger_than_the_first_buffer_is_read_whole()
    {
        using var game = await Connect();
        var name = new string('n', 100_000);
        await Send(game, Created("a") + $$$"""{"Event":"ReplayCreated","Data":{"MatchGuid":"b","FileName":"{{{name}}}"}}""" + Created("c"));
        Assert.Equal("a", Next().MatchGuid);
        Assert.Equal(name, Next().FileName);
        Assert.Equal("c", Next().MatchGuid);
    }

    [Fact]
    public async Task Connects_only_between_start_and_stop_and_again_after_a_loss()
    {
        await Task.Delay(200);
        Assert.False(_game.Pending());
        Assert.Equal(StatsApiStatus.Stopped, _client.Status);

        using (await Connect()) Until(StatsApiStatus.Connected);
        Until(StatsApiStatus.Connecting); // lost
        using var second = await _game.AcceptTcpClientAsync().WaitAsync(Patience);
        Until(StatsApiStatus.Connected);

        _client.Stop();
        Assert.Equal(StatsApiStatus.Stopped, _client.Status);
        Assert.Equal(0, await second.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(Patience)); // hung up
        await Task.Delay(300);
        Assert.False(_game.Pending());

        using var third = await Connect(); // the game started again
        await Send(third, Created("back"));
        Assert.Equal("back", Next().MatchGuid);
        Assert.True(await _client.SendAsync("SeekReplay", new() { ["Frame"] = 1 }));
    }

    [Fact]
    public async Task Waits_between_tries()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), new StatsApiClient().RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(30), new StatsApiClient().NoAnswerAfter);

        var client = new StatsApiClient { RetryAfter = TimeSpan.FromSeconds(1) };
        client.Start(_port);
        (await _game.AcceptTcpClientAsync().WaitAsync(Patience)).Dispose(); // lost at once
        var since = System.Diagnostics.Stopwatch.StartNew();
        using var again = await _game.AcceptTcpClientAsync().WaitAsync(Patience);
        client.Stop();
        Assert.True(since.ElapsedMilliseconds > 800, $"Tried again after {since.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task Says_no_answer_after_a_while_and_connects_when_the_game_opens_the_port()
    {
        _game.Stop();
        _client.Start(_port);
        Assert.Equal(StatsApiStatus.Connecting, _client.Status);
        Until(StatsApiStatus.NoAnswer);

        using var opened = new TcpListener(IPAddress.Loopback, _port);
        opened.Start();
        using var game = await opened.AcceptTcpClientAsync().WaitAsync(Patience);
        Until(StatsApiStatus.Connected);
    }

    [Fact]
    public async Task A_command_is_one_json_object_and_reading_goes_on()
    {
        using var game = await Connect();
        Until(StatsApiStatus.Connected);
        const string path = @"C:\Users\Michał\a ""b"".replay";
        Assert.True(await _client.SendAsync("LoadReplay", new() { ["Path"] = path }));
        await Send(game, Created("a"));
        Assert.Equal("a", Next().MatchGuid);

        _client.Stop();
        using var sent = new MemoryStream();
        await game.GetStream().CopyToAsync(sent).WaitAsync(Patience);
        Assert.Equal((byte)'\n', sent.ToArray()[^1]); // the game ignores a command without it
        using var command = JsonDocument.Parse(sent.ToArray()); // throws on a second object
        Assert.Equal(["Command", "Data"], command.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("LoadReplay", command.RootElement.GetProperty("Command").GetString());
        Assert.Equal(path, command.RootElement.GetProperty("Data").GetProperty("Path").GetString());
        Assert.Contains("Michał", Encoding.UTF8.GetString(sent.ToArray()));
    }

    [Fact]
    public async Task Reading_goes_on_while_a_command_is_stuck_and_stop_ends_the_command()
    {
        using var game = await Connect();
        Until(StatsApiStatus.Connected);
        // The game reads none of them. Windows takes the first one whole into its own buffer, so one is not enough; the last one
        // ends only after the one that is stuck.
        var path = new string('x', 10_000_000);
        var stuck = Enumerable.Range(0, 3).Select(_ => _client.SendAsync("LoadReplay", new() { ["Path"] = path })).ToList()[^1];
        await Send(game, Created("a"));
        Assert.Equal("a", Next().MatchGuid);
        Assert.False(stuck.IsCompleted);

        _client.Stop();
        Assert.False(await stuck.WaitAsync(Patience));
    }

    [Fact]
    public async Task A_command_without_a_connection_is_false_and_never_sent_later()
    {
        Assert.False(await _client.SendAsync("SeekReplay", new() { ["Frame"] = 1 }));
        using var game = await Connect();
        Until(StatsApiStatus.Connected);
        _client.Stop();
        Assert.Equal(0, await game.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(Patience));
    }

    [Fact]
    public async Task A_command_right_after_stop_is_false()
    {
        for (var i = 0; i < 50; i++)
        {
            using var game = await Connect();
            Until(StatsApiStatus.Connected);
            _client.Stop();
            Assert.False(await _client.SendAsync("SeekReplay", new() { ["Frame"] = 1 }));
        }
    }

    [Fact]
    public async Task Statuses_come_in_order_and_a_slow_handler_does_not_block_stop()
    {
        var seen = new BlockingCollection<StatsApiStatus>();
        using var reached = new SemaphoreSlim(0);
        using var goOn = new SemaphoreSlim(0);
        _client.StatusChanged += s =>
        {
            if (s == StatsApiStatus.Connected) { reached.Release(); goOn.Wait(Patience); }
            seen.Add(s);
        };
        using var game = await Connect();
        Assert.True(await reached.WaitAsync(Patience));
        await Task.Run(_client.Stop).WaitAsync(Patience); // while the handler is still busy with Connected
        goOn.Release();
        Assert.Equal([StatsApiStatus.Connecting, StatsApiStatus.Connected, StatsApiStatus.Stopped],
            Enumerable.Range(0, 3).Select(_ => seen.TryTake(out var s, Patience) ? s : throw new TimeoutException()));
    }

    [Fact]
    public async Task A_handler_may_stop_the_client()
    {
        _client.StatusChanged += s => { if (s == StatsApiStatus.Connected) _client.Stop(); };
        using var game = await Connect();
        Until(StatsApiStatus.Stopped);
        Assert.Equal(0, await game.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(Patience));
    }

    [Fact]
    public async Task A_handler_that_throws_loses_only_that_event()
    {
        _client.EventReceived += e => { if (e.MatchGuid == "bad") throw new InvalidOperationException("handler"); };
        _client.StatusChanged += s => { if (s == StatsApiStatus.Connected) throw new InvalidOperationException("handler"); };
        using var game = await Connect();
        await Send(game, Created("bad") + Created("good"));
        Assert.Equal(["bad", "good"], [Next().MatchGuid, Next().MatchGuid]);
        Assert.Equal(StatsApiStatus.Connected, _client.Status);
    }
}
