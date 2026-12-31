using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>What the coach said about one game. Plain and serializable, keyed by the replay file.</summary>
public sealed record GameDebrief(string File, DateTime PlayedAt, string Result, string? Take);

/// <summary>A question the player asked and the coach's answer. Only answered ones are kept.</summary>
public sealed record QuestionDebrief(DateTime At, string Question, string Answer);

/// <summary>One session: when it ran, its games (by replay file), the record, and the coach's summary if he gave one.</summary>
public sealed record SessionDebrief(DateTime Start, DateTime End, IReadOnlyList<string> Files, int Wins, int Losses, string? Summary);

/// <summary>
/// The seam for the coach's words. Games and their metrics already live in <see cref="GameHistory"/>; this holds only what the
/// coach said about them: <see cref="FileDebriefStore"/> in the app, <see cref="InMemoryDebriefStore"/> in tests.
/// </summary>
public interface IDebriefStore
{
    void Save(GameDebrief game);
    void Save(SessionDebrief session);
    GameDebrief? Game(string file);
    /// <summary>Oldest first.</summary>
    IReadOnlyList<GameDebrief> Games();
    void Save(QuestionDebrief question);
    /// <summary>Oldest first.</summary>
    IReadOnlyList<QuestionDebrief> Questions();
    IReadOnlyList<SessionDebrief> Sessions();
    /// <summary>Sets who is being coached; words kept for someone else are dropped (same rule as <see cref="GameHistory.SetPlayer"/>).</summary>
    void SetPlayer(string playerId);
}

public sealed class InMemoryDebriefStore : IDebriefStore
{
    readonly Dictionary<string, GameDebrief> _games = new(StringComparer.OrdinalIgnoreCase);
    readonly List<SessionDebrief> _sessions = [];
    readonly List<QuestionDebrief> _questions = [];
    readonly Lock _lock = new();

    public void Save(GameDebrief game) { lock (_lock) _games[game.File] = game; }

    public void Save(SessionDebrief session)
    {
        lock (_lock)
        {
            _sessions.RemoveAll(s => s.Start == session.Start);
            _sessions.Add(session);
        }
    }

    public void Save(QuestionDebrief question) { lock (_lock) _questions.Add(question); }
    public IReadOnlyList<QuestionDebrief> Questions() { lock (_lock) return [.. _questions]; }
    public IReadOnlyList<GameDebrief> Games() { lock (_lock) return [.. _games.Values.OrderBy(g => g.PlayedAt)]; }
    public GameDebrief? Game(string file) { lock (_lock) return _games.GetValueOrDefault(file); }

    public IReadOnlyList<SessionDebrief> Sessions() { lock (_lock) return [.. _sessions.OrderBy(s => s.Start)]; }

    string? _player;
    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_player is { } old && old != playerId) { _games.Clear(); _sessions.Clear(); _questions.Clear(); }
            _player = playerId;
        }
    }
}

/// <summary>
/// The coach's words on disk (debriefs.json next to history.json), so the last session, its summary and each game's take
/// come back after a restart. Same JSON + temp-file write as <see cref="GameHistory"/>; a file for another player starts fresh.
/// A file that cannot be read (locked) is never overwritten in that run; a corrupt one is kept as debriefs.json.bad first.
/// A failed write only costs the words of this run.
/// </summary>
public sealed partial class FileDebriefStore : IDebriefStore
{
    sealed class Store
    {
        public int Version { get; set; } = 1;
        public string? PlayerId { get; set; }
        public Dictionary<string, GameDebrief?>? Games { get; set; }
        public List<SessionDebrief?>? Sessions { get; set; }
        /// <summary>Absent in older files: they load as they are, and the version stays 1.</summary>
        public List<QuestionDebrief?>? Questions { get; set; }
    }

    [System.Text.Json.Serialization.JsonSerializable(typeof(Store))]
    partial class DebriefJson : System.Text.Json.Serialization.JsonSerializerContext; // compile-time JSON for Native AOT

    readonly string _path;
    readonly bool _readOnly;
    readonly Lock _lock = new();
    string? _player;
    readonly Dictionary<string, GameDebrief> _games = new(StringComparer.OrdinalIgnoreCase);
    readonly List<SessionDebrief> _sessions = [];
    readonly List<QuestionDebrief> _questions = [];
    readonly Action? _busy;
    readonly SaveFailures _failures = new();
    /// <summary>Gets a line when a write failed; the app keeps it in app.log.</summary>
    public Action<string>? Log { get; set; }

    FileDebriefStore(string path, string? player, bool readOnly = false, Action? busy = null)
    {
        _path = path; _player = player; _readOnly = readOnly; _busy = busy;
    }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(GameHistory.DefaultPath)!, "debriefs.json");

    public static FileDebriefStore Load(string? playerId, string? path = null) => Load(playerId, path, busy: null);

    /// <param name="busy">Called each time the file is found held, before the wait; tests use it to release their hold.</param>
    internal static FileDebriefStore Load(string? playerId, string? path, Action? busy)
    {
        path ??= DefaultPath;
        string text;
        try
        {
            if (!File.Exists(path)) return new(path, playerId, busy: busy);
            text = Retry(() => File.ReadAllText(path), busy);
        }
        // Locked or not ours to read: start empty and leave the file alone this run, so its words are not overwritten.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(path, playerId, readOnly: true, busy); }

        Store? s;
        try { s = System.Text.Json.JsonSerializer.Deserialize(text, DebriefJson.Default.Store); }
        catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException or ArgumentException) { s = null; }
        if (s is not { Version: 1 })
        {
            // Corrupt or from a newer version: keep a copy before the next write replaces it.
            try { AtomicFile.KeepDamaged(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(path, playerId, readOnly: true, busy); }
            return new(path, playerId, busy: busy);
        }
        if (s.PlayerId != playerId && s.PlayerId is not null && playerId is not null) return new(path, playerId, busy: busy);

        // Hand-edited or half-written entries are dropped one by one; keys differing only in case keep the last.
        var store = new FileDebriefStore(path, s.PlayerId ?? playerId, busy: busy);
        foreach (var (file, game) in s.Games ?? [])
            if (game is not null) store._games[file] = game with { File = file };
        foreach (var session in s.Sessions ?? [])
            if (session is not null) store._sessions.Add(session with { Files = [.. (session.Files ?? []).OfType<string>()] });
        foreach (var q in s.Questions ?? [])
            if (q is { Question.Length: > 0, Answer.Length: > 0 }) store._questions.Add(q);
        return store;
    }

    public void Save(GameDebrief game)
    {
        lock (_lock) { _games[game.File] = game; Write("take"); }
    }

    public void Save(SessionDebrief session)
    {
        lock (_lock)
        {
            _sessions.RemoveAll(s => s.Start == session.Start);
            _sessions.Add(session);
            Write("session");
        }
    }

    const int KeptQuestions = 200;

    public void Save(QuestionDebrief question)
    {
        lock (_lock)
        {
            _questions.Add(question);
            if (_questions.Count > KeptQuestions) _questions.RemoveAt(0);
            Write("answer");
        }
    }

    public IReadOnlyList<QuestionDebrief> Questions() { lock (_lock) return [.. _questions]; }

    public IReadOnlyList<GameDebrief> Games() { lock (_lock) return [.. _games.Values.OrderBy(g => g.PlayedAt)]; }

    public GameDebrief? Game(string file) { lock (_lock) return _games.GetValueOrDefault(file); }

    public IReadOnlyList<SessionDebrief> Sessions() { lock (_lock) return [.. _sessions.OrderBy(s => s.Start)]; }

    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_player == playerId) return;
            if (_player is not null) { _games.Clear(); _sessions.Clear(); _questions.Clear(); }
            _player = playerId;
            Write("player");
        }
    }

    /// <summary>Called under the lock, so two threads never share the temp file or move it at once.</summary>
    void Write(string what)
    {
        if (_readOnly) return;
        var text = System.Text.Json.JsonSerializer.Serialize(new Store
        {
            PlayerId = _player, Games = _games.ToDictionary(e => e.Key, e => (GameDebrief?)e.Value), Sessions = [.. _sessions], Questions = [.. _questions],
        }, DebriefJson.Default.Store);
        // Still held after the retries: these words are lost (AtomicFile leaves no half-done temp file beside it).
        try
        {
            Retry(() => { AtomicFile.Write(_path, text); return 0; }, _busy);
            _failures.Note(Log, what, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _failures.Note(Log, what, e); }
    }

    /// <summary>
    /// A virus scanner or indexer can hold a just-written file for a moment; wait it out briefly (5 tries, 50 ms apart)
    /// before treating the file as locked. Replacing a file someone holds open fails as access denied, so that is retried too.
    /// </summary>
    internal static T Retry<T>(Func<T> io, Action? busy)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return io(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 5)
            {
                busy?.Invoke();
                Thread.Sleep(50);
            }
        }
    }
}
