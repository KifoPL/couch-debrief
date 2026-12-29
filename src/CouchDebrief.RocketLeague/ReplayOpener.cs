using System.Text.Json.Nodes;

namespace CouchDebrief.RocketLeague;

/// <summary><c>AtStart</c>: it plays, but from its start.</summary>
public enum OpenedReplay { Opened, AtStart, InMatch, Failed }

/// <summary>
/// Opens a saved replay in Rocket League at a frame: LoadReplay, wait until the replay has started, SeekReplay. Right before each
/// command it checks that no match can be on. One at a time. <paramref name="send"/> is <see cref="StatsApiClient.SendAsync"/>.
/// Call everything on one thread.
/// </summary>
public sealed class ReplayOpener(Func<string, JsonObject, Task<bool>> send, MatchTracker matches, Func<TimeSpan, Task> wait)
{
    // ---- What the real game does (tried on 2026-12-29 with saved replays) ----

    /// <summary>A game this young cannot be in a match, so a connection made now has missed nothing. Not measured yet.</summary>
    public static readonly TimeSpan GameBoots = TimeSpan.FromSeconds(30);
    /// <summary>The replay has not started after this long: the game did not open it, and it never says so. A good one took 0.9 to 1.2 s to
    /// ReplayCreated and 0.4 s more to start, so this is five times that, for a slow PC.</summary>
    public static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(8);

    /// <summary>With the extension, or with Path in place of FileName, the game does nothing.</summary>
    static JsonObject Load(string path) => new() { ["FileName"] = Name(path) };
    /// <summary>The frame numbers of the file. TimeSeconds is not the time in the file.</summary>
    static JsonObject Seek(int frame) => new() { ["Frame"] = frame };
    /// <summary>The file's name without folder and extension, as ReplayCreated gives it.</summary>
    static string Name(string file)
    {
        var name = file.Split('/', '\\')[^1];
        return name.EndsWith(".replay", StringComparison.OrdinalIgnoreCase) ? name[..^".replay".Length] : name;
    }

    // ----

    TaskCompletionSource _settled = new();
    bool _created, _lost;

    internal static bool IsSame(string? asked, string? opened) =>
        asked is not null && opened is not null && Name(asked).Equals(Name(opened), StringComparison.OrdinalIgnoreCase);

    /// <summary>The replay file must be there: the game says nothing about a missing one, also not on screen. <paramref name="match"/> is the
    /// match in the file. Without it a live match could pass for the replay that is starting, so then it does not jump.</summary>
    public async Task<OpenedReplay> OpenAsync(string path, int frame, string? match)
    {
        if (matches.MayBeInMatch) return OpenedReplay.InMatch;
        (_settled, _created, _lost, matches.Asked) = (new(), false, false, (path, match));
        try
        {
            if (!await send("LoadReplay", Load(path))) return OpenedReplay.Failed;
            await Task.WhenAny(_settled.Task, wait(OpenTimeout));
            if (_lost) return OpenedReplay.Failed;
            if (matches.MayBeInMatch) return OpenedReplay.InMatch; // one began meanwhile
            if (match is null && _created && matches.Watching) return OpenedReplay.AtStart;
            return _created && matches.Watching && await send("SeekReplay", Seek(frame)) ? OpenedReplay.Opened : OpenedReplay.Failed;
        }
        finally { matches.Asked = null; }
    }

    /// <summary>After <see cref="MatchTracker.On"/>.</summary>
    public void On(StatsApiEvent news)
    {
        if (news.Kind == StatsApiEventKind.ReplayCreated) _created = IsSame(matches.Asked?.Path, news.FileName);
        if (_created && matches.Watching || matches.MayBeInMatch) _settled.TrySetResult();
    }

    /// <summary>The connection is gone.</summary>
    public void Lost()
    {
        _lost = true;
        _settled.TrySetResult();
    }
}
