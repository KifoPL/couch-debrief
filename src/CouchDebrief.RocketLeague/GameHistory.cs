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
    readonly SaveFailures _failures = new();
    /// <summary>Gets a line when a save failed; the app keeps it in app.log.</summary>
    public Action<string>? Log { get; set; }
    readonly Store _store;
    readonly HashSet<string> _tried = []; // replays RecountAsync could not read; not saved, for the next start may do better
    readonly Lock _lock = new();
    readonly Lock _saving = new(); // apart from _lock, so the dashboard never waits for the disk

    GameHistory(string? path, Store store) { _path = path; _store = store; }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.DefaultPath)!, "history.json");

    /// <summary>The saved games are in a file this run could not use (locked, or from a newer copy), so what is here is not all there is.</summary>
    public bool Unread { get; private init; }

    /// <summary>An empty history that never touches disk (tests, previews).</summary>
    public static GameHistory InMemory() => new(null, new Store());

    /// <summary>
    /// Loads the cache for <paramref name="playerId"/>; a cache for another player or an older analysis starts fresh.
    /// A cache from a newer analysis (a newer copy of the app) is left alone: this copy starts fresh and never saves.
    /// A damaged one is kept as history.json.bad first: its replays may be gone.
    /// </summary>
    public static GameHistory Load(string? playerId, string? path = null)
    {
        path ??= DefaultPath;
        GameHistory Apart() => new(null, new Store { PlayerId = playerId }) { Unread = true };
        try
        {
            if (File.Exists(path))
            {
                Store? s = null;
                try { s = JsonSerializer.Deserialize(File.ReadAllText(path), HistoryJson.Default.Store); }
                catch (JsonException) { }
                if (s is null) AtomicFile.KeepDamaged(path); // also a file that says only "null"
                else if (s.Version > CurrentVersion) return Apart();
                else if (s.Version == CurrentVersion && (s.PlayerId == playerId || s.PlayerId is null || playerId is null))
                {
                    if (DropNulls(s)) AtomicFile.KeepDamaged(path);
                    return new(path, s);
                }
            }
        }
        // Held by an antivirus or a sync tool: start fresh and never save this run, so its games are not overwritten.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Apart(); }
        return new(path, new Store { PlayerId = playerId });
    }

    /// <summary>JSON that parses can still have nulls where the rules need a value (a hand-edited or half-written file): only the whole games stay.</summary>
    /// <returns>True when something was missing.</returns>
    static bool DropNulls(Store s)
    {
        var missing = s.Games is null || s.Skipped is null;
        s.Games ??= [];
        s.Skipped ??= [];
        return s.Games.RemoveAll(e => e is not { Game: { File: not null, Date: not null, Me: not null, Result: not null, Score: not null, Map: not null, Conceded: not null, Players: not null } g }
            || g.Players.Values.Any(p => p is null)) > 0 || missing;
    }

    /// <summary>Sets who is being coached; games cached for someone else are dropped.</summary>
    public void SetPlayer(string playerId)
    {
        lock (_lock)
        {
            if (_store.PlayerId is { } old && old != playerId) { _store.Games.Clear(); _store.Skipped.Clear(); _tried.Clear(); _changes++; }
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

    int _changes;
    /// <summary>Another number when a game was added, counted again or dropped, so what was read stays good until then.</summary>
    public int Changes { get { lock (_lock) return _changes; } }
    /// <summary>How often the games were gone through; the tests count it, for a long history makes each time cost.</summary>
    internal int Reads { get; private set; }

    /// <summary>The games in these files, by file name. Unlike <see cref="AllGames"/> it does not look for matches saved twice, which compares every game with every other.</summary>
    public IReadOnlyDictionary<string, RocketLeagueMetrics> Find(IEnumerable<string> files)
    {
        var wanted = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, RocketLeagueMetrics>(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            Reads++;
            foreach (var e in _store.Games) if (wanted.Contains(e.Game.File)) found[e.Game.File] = e.Game;
        }
        return found;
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
            _changes++;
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

    public string? BackupPath => _path is null ? null : Path.ChangeExtension(_path, $".before-counting-{RocketLeagueMetrics.CurrentCounting}.json");

    /// <summary>
    /// Reads the replays in <paramref name="folder"/> of games counted before <see cref="RocketLeagueMetrics.CurrentCounting"/>, or with a goal
    /// against that has no start frame, or that do not say whether they went to overtime, again, newest first, and swaps in their numbers. A game whose replay cannot be read stays as it is, and so does one whose replay is not there,
    /// until a scan finds it. Each game carries its counting, so a run cut short goes on where the last save left it. The file as it was is
    /// copied first; without that copy nothing is changed. A replay that cannot be read is tried once per app run.
    /// </summary>
    /// <returns>False when there is work left for another scan: the copy could not be made, or the folder or a replay went away meanwhile.</returns>
    /// <param name="saved">Called after each save, for the dashboard.</param>
    /// <param name="busy">Asked before each replay: true leaves the rest for a later scan, which the caller has to start. The result says
    /// nothing about those.</param>
    public async Task<bool> RecountAsync(string folder, Func<string, CancellationToken, Task<RocketLeagueMetrics?>> read, Action saved, CancellationToken ct, Func<bool>? busy = null)
    {
        // Not a new counting: a goal whose games lost their replays would then have nothing fair to compare with, for numbers that are the same.
        static bool Unframed(RocketLeagueMetrics g) => g.ConcededMoments?.Any(m => m.StartFrame is null) == true;
        static bool Due(RocketLeagueMetrics g) => g.Counting < RocketLeagueMetrics.CurrentCounting || Unframed(g) || g.Overtime is null;
        List<RocketLeagueMetrics> old;
        lock (_lock)
            old = [.. _store.Games.Where(e => Due(e.Game) && !_tried.Contains(e.Game.File)).OrderByDescending(e => e.Written).Select(e => e.Game)
                .Where(g => File.Exists(Path.Combine(folder, g.File)))];
        if (old.Count == 0) return Directory.Exists(folder); // without it no replay is there either
        if (busy?.Invoke() == true) return Directory.Exists(folder);
        if (!BackUp()) return false;
        var (swapped, gone) = (0, false);
        foreach (var was in old)
        {
            ct.ThrowIfCancellationRequested();
            if (busy?.Invoke() == true) break;
            RocketLeagueMetrics? now = null;
            var path = Path.Combine(folder, was.File);
            try { now = await read(path, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { } // the old numbers stay
            ct.ThrowIfCancellationRequested(); // a new pick may have moved the history to someone else meanwhile
            if (now is null || !now.Players.ContainsKey(was.Me) || !ReplaySet.SameMatch(was, now))
            {
                if (File.Exists(path)) lock (_lock) _tried.Add(was.File);
                else gone = true;
                continue;
            }
            lock (_lock)
            {
                var i = _store.Games.FindIndex(e => ReferenceEquals(e.Game, was)); // gone or already newer: a live read was faster
                if (i >= 0) { _store.Games[i] = _store.Games[i] with { Game = now }; _changes++; }
                if (Unframed(now) || now.Overtime is null) _tried.Add(was.File); // this replay does not say it
            }
            if (++swapped % 10 == 0) { Save(); saved(); }
        }
        Save();
        saved();
        return !gone && Directory.Exists(folder);
    }

    /// <summary>Keeps the first copy: a run that goes on after a restart must not replace it with half-changed numbers.</summary>
    bool BackUp()
    {
        if (BackupPath is not { } copy || !File.Exists(_path) || File.Exists(copy)) return true;
        try
        {
            lock (_saving)
                FileDebriefStore.Retry(() =>
                {
                    File.Copy(_path, copy + ".tmp", overwrite: true);
                    File.Move(copy + ".tmp", copy); // whole or not at all
                    return 0;
                }, null);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Skip(string file, string? player = null)
    {
        lock (_lock)
            if (player is null || player == _store.PlayerId) _store.Skipped.Add(Path.GetFileName(file));
    }

    /// <summary>The games that count: duplicate saves dropped, one mode (2v2 unless <paramref name="mode"/> says otherwise), oldest first (see <see cref="ReplaySet.Select"/>).</summary>
    public IReadOnlyList<RocketLeagueMetrics> Games(int mode = 2)
    {
        lock (_lock) { Reads++; return ReplaySet.Select(_store.Games.Select(e => (e.Game, e.Written)).ToList(), mode: mode); }
    }

    /// <summary>Every mode at once, duplicates dropped, oldest first. A replay without a team size is in no mode, as before.</summary>
    public IReadOnlyList<RocketLeagueMetrics> AllGames()
    {
        lock (_lock) { Reads++; return [.. ReplaySet.Select(_store.Games.Select(e => (e.Game, e.Written)).ToList(), allModes: true).Where(g => g.TeamSize is not null)]; }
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
            try
            {
                FileDebriefStore.Retry(() => { AtomicFile.Write(_path, text); return 0; }, null); // a virus scanner may hold the last write
                _failures.Note(Log, "history", null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _failures.Note(Log, "history", e); }
        }
    }
}
