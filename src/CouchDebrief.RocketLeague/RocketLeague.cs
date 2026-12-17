using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

public static class RocketLeague
{
    public static string DefaultReplayFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Rocket League", "TAGame", "Demos");

    public static GameDefinition Definition(string? replayFolder = null) =>
        new("Rocket League", "RocketLeague", replayFolder ?? DefaultReplayFolder, "*.replay");
}
