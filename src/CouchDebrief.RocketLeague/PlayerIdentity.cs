using System.Text.Json;

namespace CouchDebrief.RocketLeague;

/// <summary>Works out which player in the replays is the person using the app.</summary>
public static class PlayerIdentity
{
    /// <summary>A player seen in the recent replays: who they are, where they play from and in how many of them.</summary>
    public sealed record Candidate(string Id, string Name, string Platform, int Games, int Of);

    /// <summary>
    /// The player's key: the platform's online id (e.g. a SteamID64) when the header has one. Epic and some console
    /// players have OnlineID 0: they are keyed by their Epic account id from the network data ("epic:…", stable
    /// across renames, see <see cref="EpicIds"/>), and by their in-game name ("name:Kestrel") when that is missing too.
    /// </summary>
    public static string? Key(JsonElement playerStat, IReadOnlyDictionary<string, string>? epicIds = null)
    {
        var name = playerStat.TryGetProperty("Name", out var n) ? n.GetString() : null;
        if (OnlineId(playerStat) is { } id and not "0") return id;
        if (string.IsNullOrEmpty(name)) return null;
        return epicIds?.GetValueOrDefault(name) is { } epic ? "epic:" + epic : "name:" + name;
    }

    /// <summary>In-game name to Epic account id, from the network frames' UniqueId (empty without network data).</summary>
    public static Dictionary<string, string> EpicIds(JsonElement replay)
    {
        var found = new Dictionary<string, string>();
        if (!replay.TryGetProperty("network_frames", out var nf) || nf.ValueKind != JsonValueKind.Object) return found;
        var objs = replay.GetProperty("objects").EnumerateArray().Select(o => o.GetString() ?? "").ToArray();
        var names = new Dictionary<int, string>();
        var epics = new Dictionary<int, string>();
        foreach (var f in nf.GetProperty("frames").EnumerateArray())
            foreach (var u in f.GetProperty("updated_actors").EnumerateArray())
            {
                var actor = u.GetProperty("actor_id").GetInt32();
                var attr = u.GetProperty("attribute");
                switch (objs[u.GetProperty("object_id").GetInt32()])
                {
                    case "Engine.PlayerReplicationInfo:PlayerName" when attr.TryGetProperty("String", out var s) && s.GetString() is { } name:
                        names[actor] = name; break;
                    case "Engine.PlayerReplicationInfo:UniqueId" when attr.TryGetProperty("UniqueId", out var uid)
                        && uid.TryGetProperty("remote_id", out var rid) && rid.ValueKind == JsonValueKind.Object
                        && rid.TryGetProperty("Epic", out var e) && e.GetString() is { Length: > 0 } epic:
                        epics[actor] = epic; break;
                }
            }
        foreach (var (actor, epic) in epics)
            if (names.TryGetValue(actor, out var name)) found[name] = epic;
        return found;
    }

    /// <summary>The human players of a parsed replay (bots skipped), keyed by <see cref="Key"/>.</summary>
    public static IEnumerable<(string Id, string Name, string Platform)> Players(JsonElement replay)
    {
        if (!replay.GetProperty("properties").TryGetProperty("PlayerStats", out var stats)) yield break;
        var epicIds = EpicIds(replay);
        foreach (var p in stats.EnumerateArray())
        {
            if (p.TryGetProperty("bBot", out var bot) && bot.ValueKind == JsonValueKind.True) continue;
            if (Key(p, epicIds) is not { } id) continue;
            yield return (id, p.GetProperty("Name").GetString() ?? "", Platform(p));
        }
    }

    /// <summary>
    /// The replay header's PlayerName (who saved it) when present, otherwise the player who shows up in most of
    /// the newest replays in the folder. Null when nothing is conclusive.
    /// </summary>
    public static async Task<string?> FindAsync(string replayPath, int sample = 15, CancellationToken ct = default)
    {
        var (players, props) = await ReadAsync(replayPath, ct);
        if (props.TryGetProperty("PlayerName", out var saver) && players.FirstOrDefault(p => p.Name == saver.GetString()).Id is { } owner)
            return owner;

        var counts = players.ToDictionary(p => p.Id, _ => 0);
        foreach (var f in Recent(Path.GetDirectoryName(replayPath)!, sample, except: replayPath))
        {
            try
            {
                foreach (var p in (await ReadAsync(f.FullName, ct)).Players)
                    if (counts.ContainsKey(p.Id)) counts[p.Id]++;
            }
            catch (Exception e) when (e is not OperationCanceledException) { } // skip unreadable replays
        }
        var ranked = counts.OrderByDescending(c => c.Value).ToList();
        // the owner is in every replay; a regular teammate could tie, so demand a clear winner
        return ranked.Count > 0 && ranked[0].Value > 0 && (ranked.Count == 1 || ranked[0].Value > ranked[1].Value) ? ranked[0].Key : null;
    }

    /// <summary>Everyone in the newest replays who could be you, most often first (see <see cref="Rank"/>).</summary>
    public static async Task<IReadOnlyList<Candidate>> CandidatesAsync(string folder, int sample = 15, CancellationToken ct = default)
    {
        var seen = new Dictionary<string, (string Name, string Platform, int Games)>();
        var read = 0;
        foreach (var f in Recent(folder, sample))
        {
            try
            {
                var (players, _) = await ReadAsync(f.FullName, ct);
                read++;
                foreach (var p in players)
                    seen[p.Id] = (p.Name, p.Platform, seen.GetValueOrDefault(p.Id).Games + 1);
            }
            catch (Exception e) when (e is not OperationCanceledException) { } // skip unreadable replays
        }
        return Rank(seen.Select(s => new Candidate(s.Key, s.Value.Name, s.Value.Platform, s.Value.Games, read)));
    }

    /// <summary>Seen in at least two replays (one-off opponents only when there is nobody else), most often first, at most six.</summary>
    public static IReadOnlyList<Candidate> Rank(IEnumerable<Candidate> all)
    {
        var list = all.OrderByDescending(c => c.Games).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var regulars = list.Where(c => c.Games >= 2).ToList();
        return (regulars.Count > 0 ? regulars : list).Take(6).ToList();
    }

    /// <summary>Reads the header only, plus the network data when someone has OnlineID 0 (for their Epic id).</summary>
    static async Task<(List<(string Id, string Name, string Platform)> Players, JsonElement Props)> ReadAsync(string path, CancellationToken ct)
    {
        using var doc = await Rrrocket.ParseAsync(path, network: false, ct);
        var props = doc.RootElement.GetProperty("properties");
        var needsNetwork = props.TryGetProperty("PlayerStats", out var stats) && stats.EnumerateArray().Any(p => OnlineId(p) == "0");
        using var full = needsNetwork ? await Rrrocket.ParseAsync(path, network: true, ct) : null;
        return (Players((full ?? doc).RootElement).ToList(), props.Clone());
    }

    static IEnumerable<FileInfo> Recent(string folder, int sample, string? except = null) =>
        !Directory.Exists(folder) ? [] : new DirectoryInfo(folder).EnumerateFiles("*.replay")
            .Where(f => except is null || f.FullName != Path.GetFullPath(except))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(sample);

    static string? OnlineId(JsonElement playerStat) =>
        !playerStat.TryGetProperty("OnlineID", out var id) ? null : id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();

    /// <summary>Steam, Epic, PlayStation, Xbox or Switch from the header's OnlinePlatform; empty when unknown.</summary>
    static string Platform(JsonElement p)
    {
        var raw = p.TryGetProperty("Platform", out var pl)
            ? pl.ValueKind == JsonValueKind.Object && pl.TryGetProperty("value", out var v) ? v.GetString() : pl.ToString()
            : null;
        if (raw is null) return "";
        bool Has(string s) => raw.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Has("Steam") ? "Steam" : Has("Epic") ? "Epic" : Has("PS4") || Has("PS5") ? "PlayStation"
            : Has("Dingo") || Has("Xbox") ? "Xbox" : Has("Switch") ? "Switch" : "";
    }
}
