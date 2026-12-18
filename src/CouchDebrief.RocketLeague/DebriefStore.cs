namespace CouchDebrief.RocketLeague;

/// <summary>What the coach said about one game. Plain and serializable, keyed by the replay file.</summary>
public sealed record GameDebrief(string File, DateTime PlayedAt, string Result, string? Take);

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
    IReadOnlyList<SessionDebrief> Sessions();
    /// <summary>Sets who is being coached; words kept for someone else are dropped (same rule as <see cref="GameHistory.SetPlayer"/>).</summary>
    void SetPlayer(string playerId);
}

public sealed class InMemoryDebriefStore : IDebriefStore
{
    readonly Dictionary<string, GameDebrief> _games = new(StringComparer.OrdinalIgnoreCase);
    readonly List<SessionDebrief> _sessions = [];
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

    public GameDebrief? Game(string file) { lock (_lock) return _games.GetValueOrDefault(file); }

    public IReadOnlyList<SessionDebrief> Sessions() { lock (_lock) return [.. _sessions.OrderBy(s => s.Start)]; }

    string? _player;
    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_player is { } old && old != playerId) { _games.Clear(); _sessions.Clear(); }
            _player = playerId;
        }
    }
}

/// <summary>
/// The coach's words on disk (debriefs.json next to history.json), so the last session, its summary and each game's take
/// come back after a restart. Same JSON + temp-file write as <see cref="GameHistory"/>; a file for another player starts fresh.
/// A failed write only costs the words of this run.
/// </summary>
public sealed class FileDebriefStore : IDebriefStore
{
    sealed class Store
    {
        public int Version { get; set; } = 1;
        public string? PlayerId { get; set; }
        public Dictionary<string, GameDebrief> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<SessionDebrief> Sessions { get; set; } = [];
    }

    readonly string _path;
    readonly Store _store;
    readonly Lock _lock = new();

    FileDebriefStore(string path, Store store) { _path = path; _store = store; }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(GameHistory.DefaultPath)!, "debriefs.json");

    public static FileDebriefStore Load(string? playerId, string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && System.Text.Json.JsonSerializer.Deserialize<Store>(File.ReadAllText(path)) is { Version: 1 } s
                && (s.PlayerId == playerId || s.PlayerId is null || playerId is null))
            {
                s.Games = new(s.Games ?? [], StringComparer.OrdinalIgnoreCase); // a hand-edited "Games": null loads empty
                s.Sessions ??= [];
                return new(path, s);
            }
        }
        // Unreadable or corrupt: start empty; history.json is a separate file and is never touched here.
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
        return new(path, new Store { PlayerId = playerId });
    }

    public void Save(GameDebrief game) { lock (_lock) _store.Games[game.File] = game; Write(); }

    public void Save(SessionDebrief session)
    {
        lock (_lock)
        {
            _store.Sessions.RemoveAll(s => s.Start == session.Start);
            _store.Sessions.Add(session);
        }
        Write();
    }

    public GameDebrief? Game(string file) { lock (_lock) return _store.Games.GetValueOrDefault(file); }

    public IReadOnlyList<SessionDebrief> Sessions() { lock (_lock) return [.. _store.Sessions.OrderBy(s => s.Start)]; }

    public void SetPlayer(string playerId)
    {
        bool changed;
        lock (_lock)
        {
            changed = _store.PlayerId != playerId;
            if (_store.PlayerId is { } old && old != playerId) { _store.Games.Clear(); _store.Sessions.Clear(); }
            _store.PlayerId = playerId;
        }
        if (changed) Write();
    }

    void Write()
    {
        string text;
        lock (_lock) text = System.Text.Json.JsonSerializer.Serialize(_store);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
