using System.Text.Json;
using System.Text.Json.Serialization;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>
/// The current 15-game goal on disk (goals.json next to history.json), with everything its verdict needs, so a restart or a
/// rebuilt history changes nothing. The same rules as <see cref="FileDebriefStore"/>: a file for another player starts fresh, a
/// locked one is read again later and never written before that, a damaged one is kept as goals.json.bad first.
/// </summary>
public sealed partial class GoalStore
{
    sealed class Store
    {
        public int Version { get; set; } = 1;
        public string? PlayerId { get; set; }
        public Goal? Goal { get; set; }
    }

    [JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)] // as in GameHistory, where the numbers come from
    [JsonSerializable(typeof(Store))]
    partial class GoalJson : JsonSerializerContext; // compile-time JSON for Native AOT

    readonly string? _path; // null: only in memory
    readonly Lock _lock = new();
    string? _player;
    Goal? _goal;
    readonly SaveFailures _failures = new();
    /// <summary>Gets a line when a write failed; the app keeps it in app.log.</summary>
    public Action<string>? Log { get; set; }

    GoalStore(string? path, string? player) { _path = path; _player = player; }

    /// <summary>The file is there but could not be read yet. Whether there is a goal is not known, so none is offered and nothing written.</summary>
    public bool Unread { get; private set; }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(GameHistory.DefaultPath)!, "goals.json");

    /// <summary>A store that never touches disk (tests, previews).</summary>
    public static GoalStore InMemory() => new(null, null);

    public static GoalStore Load(string? playerId, string? path = null)
    {
        var store = new GoalStore(path ?? DefaultPath, playerId);
        store.Read(patient: true);
        return store;
    }

    /// <summary>Tries a file that was locked once more; does nothing when it has been read.</summary>
    public void ReadAgain() { lock (_lock) if (Unread) Read(patient: false); }

    /// <param name="patient">Wait a moment for a locked file; not on a refresh, which runs on the UI thread and comes again.</param>
    void Read(bool patient)
    {
        try
        {
            if (File.Exists(_path))
            {
                var text = patient ? FileDebriefStore.Retry(() => File.ReadAllText(_path), null) : File.ReadAllText(_path);
                Store? s;
                try { s = JsonSerializer.Deserialize(text, GoalJson.Default.Store); }
                catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException) { s = null; }
                if (s is not { Version: 1 } || s.Goal is { } g && !Usable(g))
                    AtomicFile.KeepDamaged(_path); // damaged or from a newer version: kept before the next write replaces it
                else if (s.PlayerId is null || _player is null || s.PlayerId == _player) (_player, _goal) = (s.PlayerId ?? _player, s.Goal);
            }
            Unread = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Unread = true; }
    }

    /// <summary>JSON that parses can still miss what the rules need (a hand-edited or half-written file).</summary>
    static bool Usable(Goal g)
    {
        static bool Whole(IReadOnlyList<GoalGame>? games) => games is not null && games.All(x => x is { File: not null, Result: not null });
        return Goals.Stats.FirstOrDefault(s => s.Key == g.Stat) is { } stat && g.Mode > 0 && Whole(g.Baseline) && Whole(g.Games)
               && Goals.Value(stat, g.Baseline) is not null && (g.Result is null || g.Games.Count == Goals.Length);
    }

    public Goal? Goal { get { lock (_lock) return _goal; } }

    /// <summary>Keeps this goal, or none.</summary>
    public void Save(Goal? goal) { lock (_lock) { _goal = goal; Write(); } }

    /// <summary>Sets who is being coached; a goal set by someone else is dropped (same rule as <see cref="GameHistory.SetPlayer"/>).</summary>
    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_player == playerId) return;
            if (_player is not null) _goal = null;
            _player = playerId;
            Write();
        }
    }

    /// <summary>Called under the lock. A failed write only costs what changed since the last one.</summary>
    void Write()
    {
        if (_path is null || Unread) return;
        var text = JsonSerializer.Serialize(new Store { PlayerId = _player, Goal = _goal }, GoalJson.Default.Store);
        try
        {
            FileDebriefStore.Retry(() => { AtomicFile.Write(_path, text); return 0; }, null);
            _failures.Note(Log, "goal", null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _failures.Note(Log, "goal", e); }
    }
}
