namespace CouchDebrief.RocketLeague;

/// <summary>What the coach said about one game. Plain and serializable, keyed by the replay file, so issue #4 can save it as is.</summary>
public sealed record GameDebrief(string File, DateTime PlayedAt, string Result, string? Take);

/// <summary>One session: when it ran, its games (by replay file), the record, and the coach's summary if he gave one.</summary>
public sealed record SessionDebrief(DateTime Start, DateTime End, IReadOnlyList<string> Files, int Wins, int Losses, string? Summary);

/// <summary>
/// The seam for the coach's words. Games and their metrics already live in <see cref="GameHistory"/>; this holds only what the
/// coach said about them. In memory for now; issue #4 swaps in a file-backed version behind the same interface.
/// </summary>
public interface IDebriefStore
{
    void Save(GameDebrief game);
    void Save(SessionDebrief session);
    GameDebrief? Game(string file);
    IReadOnlyList<SessionDebrief> Sessions();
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
}
