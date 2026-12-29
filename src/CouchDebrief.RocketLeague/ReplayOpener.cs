using System.Text.Json.Nodes;

namespace CouchDebrief.RocketLeague;

/// <summary><c>AtStart</c>: it plays, but from its start. <c>Behind</c>: at the goal, but the game's window did not come to the front.
/// <c>InMatch</c>: something else is on now, nothing to say about the replay.</summary>
public enum OpenedReplay { Opened, AtStart, Behind, InMatch, Failed }

/// <summary>Whose window has the keyboard. <c>Game</c>: Rocket League's, and it is not minimized.</summary>
public enum InFront { App, Game, Other }

/// <summary>Rocket League's window. Tests replace it.</summary>
public interface IGameWindow
{
    InFront Front { get; }
    /// <summary>Asks for it once; look at <see cref="Front"/> to see if it came.</summary>
    void Bring();
}

/// <summary>
/// Opens a saved replay in Rocket League at a frame: LoadReplay, bring the game to the front, wait until the replay has started and can
/// be seen, SeekReplay. Right before each command it checks that no match can be on. One at a time. <paramref name="send"/> is <see cref="StatsApiClient.SendAsync"/>.
/// Without a
/// <paramref name="window"/> the front is left alone. Call everything on one thread.
/// </summary>
public sealed class ReplayOpener(Func<string, JsonObject, Task<bool>> send, MatchTracker matches, Func<TimeSpan, Task> wait, IGameWindow? window = null)
{
    // ---- What the real game does (tried on 2026-12-29 with saved replays) ----

    /// <summary>A game this young cannot be in a match, so a connection made now has missed nothing. Not measured yet.</summary>
    public static readonly TimeSpan GameBoots = TimeSpan.FromSeconds(30);
    /// <summary>The replay has not started after this long: the game did not open it, and it never says so. A good one took 0.9 to 1.2 s to
    /// ReplayCreated and 0.4 s more to start, so this is five times that, for a slow PC.</summary>
    public static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(8);

    /// <summary>After this long the jump goes out anyway, seen or not. A guess: how long the game takes from minimized is not measured.</summary>
    public static readonly TimeSpan FrontTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan FrontCheck = TimeSpan.FromSeconds(0.1);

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
    bool _created, _lost, _brought;

    internal static bool IsSame(string? asked, string? opened) =>
        asked is not null && opened is not null && Name(asked).Equals(Name(opened), StringComparison.OrdinalIgnoreCase);

    /// <summary>The replay file must be there: the game says nothing about a missing one, also not on screen. <paramref name="match"/> is the
    /// match in the file. Without it a live match could pass for the replay that is starting, so then it does not jump.</summary>
    public async Task<OpenedReplay> OpenAsync(string path, int frame, string? match)
    {
        if (matches.MayBeInMatch) return OpenedReplay.InMatch;
        (_settled, _created, _lost, _brought, matches.Asked) = (new(), false, false, false, (path, match));
        try
        {
            if (!await send("LoadReplay", Load(path))) return OpenedReplay.Failed;
            await Task.WhenAny(_settled.Task, wait(OpenTimeout));
            if (_lost) return OpenedReplay.Failed;
            if (matches.MayBeInMatch) return OpenedReplay.InMatch; // one began meanwhile
            if (!_created || !matches.Watching) return OpenedReplay.Failed;
            if (match is null) return OpenedReplay.AtStart;
            var replay = matches.Viewing;
            bool Playing() => !_lost && matches.Watching && matches.Viewing == replay;
            for (var waited = TimeSpan.Zero; _brought && window!.Front != InFront.Game && Playing() && waited < FrontTimeout; waited += FrontCheck)
                await wait(FrontCheck);
            if (_lost) return OpenedReplay.Failed;
            if (matches.MayBeInMatch || !Playing()) return OpenedReplay.InMatch; // a match began, or the player went on to something else
            var seen = window is null or { Front: InFront.Game };
            return !await send("SeekReplay", Seek(frame)) ? OpenedReplay.Failed : seen ? OpenedReplay.Opened : OpenedReplay.Behind;
        }
        finally { matches.Asked = null; }
    }

    /// <summary>After <see cref="MatchTracker.On"/>.</summary>
    public void On(StatsApiEvent news)
    {
        if (news.Kind == StatsApiEventKind.ReplayCreated)
        {
            _created = IsSame(matches.Asked?.Path, news.FileName);
            // Only now: a replay that does not open would throw the player out of the app for nothing. Never away from a third program.
            if (_created && !_brought && !matches.MayBeInMatch && window is { Front: InFront.App })
            {
                _brought = true;
                window.Bring();
            }
        }
        if (_created && matches.Watching || matches.MayBeInMatch) _settled.TrySetResult();
    }

    /// <summary>The connection is gone.</summary>
    public void Lost()
    {
        _lost = true;
        _settled.TrySetResult();
    }
}
