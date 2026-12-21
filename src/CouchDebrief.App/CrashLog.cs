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
}
