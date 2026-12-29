using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

public static class RocketLeague
{
    public static string DefaultReplayFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Rocket League", "TAGame", "Demos");

    public static GameDefinition Definition(string? replayFolder = null) =>
        new("Rocket League", "RocketLeague", replayFolder ?? DefaultReplayFolder, "*.replay");

    /// <summary>
    /// The game's Stats API settings. They sit in <c>Config</c> beside <c>Demos</c>: beside the player's own replay folder when that is
    /// the game's (Documents moved, or another Windows user), else in the default place. The file itself is often not there.
    /// </summary>
    public static string StatsApiFile(string? replayFolder = null)
    {
        var demos = Path.TrimEndingDirectorySeparator(replayFolder ?? "");
        if (Is(demos, "Demos") && Path.GetDirectoryName(demos) is { } game && Is(game, "TAGame") && Directory.Exists(Path.Combine(game, "Config")))
            return Path.Combine(game, "Config", "TAStatsAPI.ini");
        return Path.Combine(Path.GetDirectoryName(DefaultReplayFolder)!, "Config", "TAStatsAPI.ini");

        static bool Is(string folder, string name) => Path.GetFileName(folder).Equals(name, StringComparison.OrdinalIgnoreCase);
    }
}
