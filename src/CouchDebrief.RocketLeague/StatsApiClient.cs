using System.Net;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CouchDebrief.RocketLeague;

/// <summary><c>NoAnswer</c>: <see cref="StatsApiClient.Start"/> was a while ago and there is still no connection. When
/// <see cref="StatsApiSetup.NeedsRestart"/> is true, that is why.</summary>
public enum StatsApiStatus { Stopped, Connecting, Connected, NoAnswer }

/// <summary>The game events the app uses. Each name is the name on the wire; every other event is skipped.</summary>
public enum StatsApiEventKind { MatchCreated, MatchInitialized, MatchEnded, PodiumStart, MatchDestroyed, ReplayCreated }

/// <summary>One event from the game. The values come from a socket: do not trust them, <paramref name="FileName"/> above all.</summary>
/// <param name="MatchGuid">Empty for an offline match, and for <c>ReplayCreated</c>, which names no match.</param>
/// <param name="WinnerTeamNum">Set for <c>MatchEnded</c>; -1 is no contest.</param>
/// <param name="FileName">Set for <c>ReplayCreated</c>.</param>
public sealed record StatsApiEvent(StatsApiEventKind Kind, string MatchGuid, int? WinnerTeamNum = null, string? FileName = null);

/// <summary>
/// Reads Rocket League's Stats API (TCP on this PC, the game is the server) and sends commands to it. Light, because it runs
/// next to the game: it sleeps until the game sends something, and reads only the name of an event nobody uses.
/// Events come on a background thread, one at a time and in order. A handler that throws loses only the event it got.
/// </summary>
public sealed class StatsApiClient
{
    /// <summary>A message larger than this is a broken stream: the client drops the connection.</summary>
    internal const int MaxMessage = 1 << 20;

    static readonly (StatsApiEventKind Kind, byte[] Name)[] Known =
        [.. Enum.GetValues<StatsApiEventKind>().Select(k => (k, System.Text.Encoding.UTF8.GetBytes(k.ToString())))];

    readonly Lock _lock = new();
    readonly SemaphoreSlim _sending = new(1, 1); // one whole command at a time
    readonly Queue<StatsApiStatus> _news = []; // statuses not told yet
    bool _telling;
    CancellationTokenSource? _cts;
    Task _run = Task.CompletedTask;
    volatile NetworkStream? _stream;

    internal TimeSpan RetryAfter { get; init; } = TimeSpan.FromSeconds(5);
    internal TimeSpan NoAnswerAfter { get; init; } = TimeSpan.FromSeconds(30);

    public StatsApiStatus Status { get; private set; }
    public event Action<StatsApiStatus>? StatusChanged;
    public event Action<StatsApiEvent>? EventReceived;

    /// <summary>Call when the game starts. Connects, and connects again after a loss, until <see cref="Stop"/>. Does nothing when started.</summary>
    public void Start(int port)
    {
        lock (_lock)
        {
            if (_cts is not null) return;
            _cts = new();
            var (previous, ct) = (_run, _cts.Token);
            Set(StatsApiStatus.Connecting);
            _run = Task.Run(async () =>
            {
                await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // two runs never share _stream
                await RunAsync(port, ct);
            }, CancellationToken.None);
        }
        Tell();
    }

    /// <summary>Call when the game closes, or when no feature needs the API.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (_cts is null) return;
            _cts.Cancel(); // not disposed: the run still ending holds its token
            _cts = null;
            _stream = null; // no command goes out from here on
            Set(StatsApiStatus.Stopped);
        }
        Tell();
    }

    /// <summary>
    /// Sends one command, for example <c>SendAsync("SeekReplay", new() { ["Frame"] = 120 })</c>. True when it went out: the game
    /// never answers. False without a connection; the command is not kept for later.
    /// </summary>
    public async Task<bool> SendAsync(string command, JsonObject data)
    {
        using var json = new MemoryStream();
        // Relaxed: a path like "C:\Users\Michał" goes out as plain UTF-8, not as \u escapes.
        using (var writer = new Utf8JsonWriter(json, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("Command", command);
            writer.WritePropertyName("Data");
            data.WriteTo(writer);
            writer.WriteEndObject();
        }
        json.WriteByte((byte)'\n'); // the game says nothing and does nothing without it
        if (_stream is not { } stream) return false;
        await _sending.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_stream != stream) return false; // lost or stopped while another command went out
            await stream.WriteAsync(json.GetBuffer().AsMemory(0, (int)json.Length)).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { return false; }
        finally { _sending.Release(); }
    }

    async Task RunAsync(int port, CancellationToken ct)
    {
        try
        {
            var lost = Environment.TickCount64; // since when there is no connection
            while (true)
            {
                try
                {
                    using var tcp = new TcpClient(AddressFamily.InterNetwork);
                    await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
                    var stream = tcp.GetStream();
                    lock (_lock)
                    {
                        ct.ThrowIfCancellationRequested(); // stopped while it connected
                        _stream = stream;
                    }
                    Report(StatsApiStatus.Connected, ct);
                    try { await ReadAsync(stream, ct); }
                    finally
                    {
                        _stream = null;
                        lost = Environment.TickCount64;
                    }
                }
                catch (Exception e) when (e is IOException or SocketException or InvalidDataException) { }
                Report(Environment.TickCount64 - lost >= NoAnswerAfter.TotalMilliseconds ? StatsApiStatus.NoAnswer : StatsApiStatus.Connecting, ct);
                await Task.Delay(RetryAfter, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Splits the stream into JSON objects: they follow each other with no length and no separator, so it counts braces
    /// outside strings. Each byte is looked at once, however the reads cut the messages.
    /// </summary>
    async Task ReadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        int start = 0, end = 0, depth = 0;
        bool inString = false, escaped = false;
        while (true)
        {
            if (end == buffer.Length)
            {
                if (start > 0)
                {
                    buffer.AsSpan(start..end).CopyTo(buffer);
                    end -= start;
                    start = 0;
                }
                else if (buffer.Length >= MaxMessage) throw new InvalidDataException("A Stats API message never ended.");
                else Array.Resize(ref buffer, buffer.Length * 2);
            }
            var read = await stream.ReadAsync(buffer.AsMemory(end), ct);
            if (read == 0) return;
            var at = end;
            end += read;
            for (; at < end; at++)
            {
                var b = buffer[at];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (b == '\\') escaped = true;
                    else if (b == '"') inString = false;
                }
                else if (b == '{')
                {
                    if (depth++ == 0) start = at;
                }
                else if (depth == 0) { } // white space or noise between messages
                else if (b == '"') inString = true;
                else if (b == '}' && --depth == 0)
                {
                    if (Parse(buffer.AsSpan(start..(at + 1))) is { } news && !ct.IsCancellationRequested) Call(EventReceived, news);
                }
            }
            if (depth == 0) start = end = 0;
        }
    }

    /// <summary>The event in one message; null for an event nobody uses, one with missing fields, or broken JSON.</summary>
    internal static StatsApiEvent? Parse(ReadOnlySpan<byte> message)
    {
        try
        {
            if (KindOf(message) is not { } kind) return null;
            var raw = JsonSerializer.Deserialize(message, StatsApiJson.Default.StatsApiEnvelope)!.Data;
            // The open source client rlstatsapi also accepts Data as a string that holds the JSON.
            var data = raw.ValueKind == JsonValueKind.String
                ? JsonSerializer.Deserialize(raw.GetString()!, StatsApiJson.Default.StatsApiData)
                : raw.Deserialize(StatsApiJson.Default.StatsApiData);
            return data switch
            {
                null => null,
                { MatchGuid: null } when kind != StatsApiEventKind.ReplayCreated => null,
                { WinnerTeamNum: null } when kind == StatsApiEventKind.MatchEnded => null,
                { FileName: null } when kind == StatsApiEventKind.ReplayCreated => null,
                _ => new(kind, data.MatchGuid ?? "", data.WinnerTeamNum, data.FileName),
            };
        }
        // InvalidOperationException: text that is not valid UTF-8, or no Data at all.
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Finds the event name without reading the rest: this is all the work an unused event costs.</summary>
    static StatsApiEventKind? KindOf(ReadOnlySpan<byte> message)
    {
        var reader = new Utf8JsonReader(message);
        reader.Read(); // {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isEvent = reader.ValueTextEquals("Event"u8);
            reader.Read();
            if (!isEvent) { reader.Skip(); continue; }
            if (reader.TokenType != JsonTokenType.String) return null;
            foreach (var (kind, name) in Known)
                if (reader.ValueTextEquals(name)) return kind;
            return null;
        }
        return null;
    }

    void Report(StatsApiStatus status, CancellationToken ct)
    {
        lock (_lock)
        {
            if (ct.IsCancellationRequested || Status == status) return; // stopped meanwhile: an old run says nothing
            Set(status);
        }
        Tell();
    }

    /// <summary>Call under the lock, and <see cref="Tell"/> after it.</summary>
    void Set(StatsApiStatus status)
    {
        Status = status;
        _news.Enqueue(status);
    }

    /// <summary>
    /// Raises the waiting statuses in order, outside the lock. One thread tells at a time; another one leaves its status to it, so
    /// <see cref="Stop"/> never waits for a handler and a handler may call it.
    /// </summary>
    void Tell()
    {
        while (true)
        {
            StatsApiStatus status;
            lock (_lock)
            {
                if (_telling || !_news.TryDequeue(out status)) return;
                _telling = true;
            }
            Call(StatusChanged, status);
            lock (_lock) _telling = false;
        }
    }

    /// <summary>A handler's mistake must not end the reading while the status still says Connected.</summary>
    static void Call<T>(Action<T>? handler, T value)
    {
        try { handler?.Invoke(value); }
        catch (Exception e) { System.Diagnostics.Trace.TraceError($"A Stats API handler failed: {e}"); }
    }
}

sealed record StatsApiEnvelope(JsonElement Data);
sealed record StatsApiData(string? MatchGuid, int? WinnerTeamNum, string? FileName);

/// <summary>Compile-time JSON, so the app runs under Native AOT (no reflection).</summary>
[JsonSerializable(typeof(StatsApiEnvelope))]
[JsonSerializable(typeof(StatsApiData))]
partial class StatsApiJson : JsonSerializerContext;
