using System.Text.Json;
using System.Text.Json.Serialization;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>
/// Every replay analysed so far, kept on disk by file name so the dashboard survives restarts and replays are
/// parsed once. Files that could not be used (unreadable, or the player is not in them) are remembered too,
/// so the backfill does not retry them on every start.
/// </summary>
public sealed partial class GameHistory
{
    public sealed record Entry(RocketLeagueMetrics Game, DateTime Written);

    sealed class Store
    {
        public int Version { get; set; } = CurrentVersion;
        public string? PlayerId { get; set; }
        public List<Entry> Games { get; set; } = [];
        public HashSet<string> Skipped { get; set; } = [];
    }

    // Bump when the analysis changes enough that cached metrics are wrong; old caches are then re-read.
    // 2: 3v3 counts every teammate (2v2 numbers unchanged). 3: a double commit needs both going for the ball and a touch.
    const int CurrentVersion = 3;

    [JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    [JsonSerializable(typeof(Store))]
    partial class HistoryJson : JsonSerializerContext; // compile-time JSON for Native AOT

    readonly string? _path;
    readonly Store _store;
    readonly Lock _lock = new();
    readonly Lock _saving = new(); // apart from _lock, so the dashboard never waits for the disk

    GameHistory(string? path, Store store) { _path = path; _store = store; }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.DefaultPath)!, "history.json");

    /// <summary>An empty history that never touches disk (tests, previews).</summary>
    public static GameHistory InMemory() => new(null, new Store());

    /// <summary>
    /// Loads the cache for <paramref name="playerId"/>; a cache for another player or an older analysis starts fresh.
    /// A cache from a newer analysis (a newer copy of the app) is left alone: this copy starts fresh and never saves.
    /// </summary>
    public static GameHistory Load(string? playerId, string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize(File.ReadAllText(path), HistoryJson.Default.Store) is { } s)
            {
                if (s.Version > CurrentVersion) return new(null, new Store { PlayerId = playerId });
                if (s.Version == CurrentVersion && (s.PlayerId == playerId || s.PlayerId is null || playerId is null))
                    return new(path, s);
            }
        }
        catch (JsonException) { }
        // Held by an antivirus or a sync tool: start fresh and never save this run, so its games are not overwritten.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(null, new Store { PlayerId = playerId }); }
        return new(path, new Store { PlayerId = playerId });
    }

    /// <summary>Sets who is being coached; games cached for someone else are dropped.</summary>
    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_store.PlayerId is { } old && old != playerId) { _store.Games.Clear(); _store.Skipped.Clear(); }
            _store.PlayerId = playerId;
        }
    }

    /// <summary>Who the history is for (a <see cref="PlayerIdentity.Key"/>).</summary>
    public string? PlayerId { get { lock (_lock) return _store.PlayerId; } }

    public bool Knows(string file)
    {
        var name = Path.GetFileName(file);
        lock (_lock) return _store.Skipped.Contains(name) || _store.Games.Any(e => e.Game.File == name);
    }

    /// <summary>Whether this file's game is here, also when another copy of the match is the one that counts.</summary>
    public bool Holds(string file) { lock (_lock) return _store.Games.Any(e => e.Game.File == file); }

    /// <summary>Keeps a game, unless it was read for someone else than the history is for now (a pick made meanwhile).</summary>
    public bool Add(RocketLeagueMetrics game, DateTime written)
    {
        lock (_lock)
        {
            if (game.PlayerId is not null && _store.PlayerId is not null && game.PlayerId != _store.PlayerId) return false;
            _store.Games.RemoveAll(e => e.Game.File == game.File);
            _store.Games.Add(new(game, written));
            return true;
        }
    }

    /// <summary>The copy of this match written before it under another file name, if it was saved twice; that copy is the one that counts.</summary>
    public RocketLeagueMetrics? EarlierCopy(RocketLeagueMetrics game)
    {
        lock (_lock)
        {
            var written = _store.Games.FirstOrDefault(e => e.Game.File == game.File)?.Written ?? DateTime.MaxValue;
            return _store.Games.Where(e => e.Game.File != game.File && e.Written <= written && ReplaySet.SameMatch(e.Game, game))
                .OrderBy(e => e.Written).Select(e => e.Game).FirstOrDefault();
        }
    }

    public void Skip(string file, string? player = null)
    {
        lock (_lock)
            if (player is null || player == _store.PlayerId) _store.Skipped.Add(Path.GetFileName(file));
    }

    /// <summary>The games that count: duplicate saves dropped, one mode (2v2 unless <paramref name="mode"/> says otherwise), oldest first (see <see cref="ReplaySet.Select"/>).</summary>
    public IReadOnlyList<RocketLeagueMetrics> Games(int mode = 2)
    {
        lock (_lock) return ReplaySet.Select(_store.Games.Select(e => (e.Game, e.Written)).ToList(), mode: mode);
    }

    /// <summary>Every mode at once, duplicates dropped, oldest first. A replay without a team size is in no mode, as before.</summary>
    public IReadOnlyList<RocketLeagueMetrics> AllGames()
    {
        lock (_lock) return [.. ReplaySet.Select(_store.Games.Select(e => (e.Game, e.Written)).ToList(), allModes: true).Where(g => g.TeamSize is not null)];
    }

    /// <summary>
    /// Writes the cache; a failed write only costs re-reading those replays next start. One save at a time: the scan and a live
    /// replay would share the temp file, and the older text could land last.
    /// </summary>
    public void Save()
    {
        if (_path is null) return;
        lock (_saving)
        {
            string text;
            lock (_lock) text = JsonSerializer.Serialize(_store, HistoryJson.Default.Store);
            try { FileDebriefStore.Retry(() => { AtomicFile.Write(_path, text); return 0; }, null); } // a virus scanner may hold the last write
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
