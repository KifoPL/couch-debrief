using System.Text.Json;

namespace CouchDebrief.RocketLeague;

/// <summary>Works out which player in the replays is the person using the app, as an online id (e.g. a SteamID64).</summary>
public static class PlayerIdentity
{
    /// <summary>
    /// The replay header's PlayerName (who saved it) when present, otherwise the online id that shows up in most of
    /// the newest replays in the folder. Ids of "0" (no platform id) are ignored. Null when nothing is conclusive.
    /// </summary>
    public static async Task<string?> FindAsync(string replayPath, int sample = 15, CancellationToken ct = default)
    {
        using var doc = await Rrrocket.ParseAsync(replayPath, network: false, ct);
        var props = doc.RootElement.GetProperty("properties");
        var players = Ids(props).ToList();
        if (props.TryGetProperty("PlayerName", out var saver) && players.FirstOrDefault(p => p.Name == saver.GetString()).Id is { } id)
            return id;

        var counts = players.ToDictionary(p => p.Id, _ => 0);
        var others = new DirectoryInfo(Path.GetDirectoryName(replayPath)!).EnumerateFiles("*.replay")
            .Where(f => f.FullName != Path.GetFullPath(replayPath)).OrderByDescending(f => f.LastWriteTimeUtc).Take(sample);
        foreach (var f in others)
        {
            try
            {
                using var o = await Rrrocket.ParseAsync(f.FullName, network: false, ct);
                foreach (var (_, oid) in Ids(o.RootElement.GetProperty("properties")))
                    if (counts.ContainsKey(oid)) counts[oid]++;
            }
            catch (Exception e) when (e is not OperationCanceledException) { } // skip unreadable replays
        }
        var ranked = counts.OrderByDescending(c => c.Value).ToList();
        // the owner is in every replay; a regular teammate could tie, so demand a clear winner
        return ranked.Count > 0 && ranked[0].Value > 0 && (ranked.Count == 1 || ranked[0].Value > ranked[1].Value) ? ranked[0].Key : null;
    }

    static IEnumerable<(string Name, string Id)> Ids(JsonElement props)
    {
        if (!props.TryGetProperty("PlayerStats", out var stats)) yield break;
        foreach (var p in stats.EnumerateArray())
        {
            if (!p.TryGetProperty("OnlineID", out var id)) continue;
            var s = id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();
            if (s is null or "0") continue;
            yield return (p.GetProperty("Name").GetString() ?? "", s);
        }
    }
}
