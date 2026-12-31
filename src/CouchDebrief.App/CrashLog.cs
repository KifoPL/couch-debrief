using System.Globalization;
using System.Reflection;
using CouchDebrief.Core;

namespace CouchDebrief.App;

/// <summary>Leaves a note when the app dies of an exception nobody caught, so a player has something to send us.</summary>
static class CrashLog
{
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.DefaultPath)!, "crash.log");

    /// <summary>Appends the time, the app version and the exception. Never throws: it runs while the app is already going down.</summary>
    public static void Append(object? error, string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var version = typeof(CrashLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} Couch Debrief {version}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { } // nothing left to tell
    }

    /// <summary>The tests point it away from the player's own.</summary>
    internal static string NotesPath { get; set; } = Path.Combine(Path.GetDirectoryName(DefaultPath)!, "app.log");

    static readonly Lock Gate = new(); // the history is saved on another thread

    /// <summary>Adds one line with the local time to app.log, next to the crash log: what the save reminder did and what could not be saved,
    /// so a player can tell us why something was not seen. No names, match ids or paths go in. Never throws, and starts the file again above 64 KB.</summary>
    public static void Note(string line, string? path = null)
    {
        try
        {
            path ??= NotesPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var held = Gate.EnterScope();
            if (new FileInfo(path) is { Exists: true, Length: > 64 * 1024 }) File.Delete(path);
            File.AppendAllText(path, $"{DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)} {line}{Environment.NewLine}");
        }
        catch (Exception) { } // a held or full disk is no reason to disturb the app
    }
}
