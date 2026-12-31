using System.Text.Json;

namespace CouchDebrief.Core;

/// <summary>One stretch of time the game was running, in local time.</summary>
public readonly record struct PlaySession(DateTime Start, DateTime End)
{
    public TimeSpan Length => End - Start;
}

/// <summary>
/// When the game ran, from the process watcher. Saved replays only cover matches the player chose to save,
/// so this is the honest source for "how long have you been playing". While the game runs the open session's
/// end is pushed forward with <see cref="Touch"/>, so a crash loses at most one interval.
/// </summary>
public sealed class PlayLog
{
    readonly string? _path; // null: the file could not be read, so this run never writes over it
    readonly List<PlaySession> _sessions;
    bool _open;
    readonly SaveFailures _failures = new();
    /// <summary>Gets a line when a save failed; the app keeps it in app.log.</summary>
    public Action<string>? Log { get; set; }

    PlayLog(string? path, List<PlaySession> sessions) { _path = path; _sessions = sessions; }

    public IReadOnlyList<PlaySession> Sessions => _sessions;

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.DefaultPath)!, "playtime.json");

    public static PlayLog Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            var list = File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), CoreJson.Default.ListPlaySession) : null;
            return new(path, list ?? []);
        }
        catch (JsonException) { return new(path, []); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(null, []); }
    }

    public void Begin(DateTime now)
    {
        if (_open) return;
        _sessions.Add(new(now, now));
        _open = true;
        Save();
    }

    public void Touch(DateTime now)
    {
        if (!_open) return;
        _sessions[^1] = _sessions[^1] with { End = now };
        Save();
    }

    public void Stop(DateTime now)
    {
        Touch(now);
        _open = false;
    }

    static readonly CoreJson PlainJson = new(new() { WriteIndented = false }); // one line, as before

    void Save()
    {
        if (_path is null) return;
        try
        {
            AtomicFile.Write(_path, JsonSerializer.Serialize(_sessions, PlainJson.ListPlaySession));
            _failures.Note(Log, "playtime", null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _failures.Note(Log, "playtime", e); } // playtime is a nice-to-have; never take the app down over it
    }
}
