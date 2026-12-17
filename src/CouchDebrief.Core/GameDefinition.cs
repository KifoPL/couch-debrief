namespace CouchDebrief.Core;

/// <summary>What the core needs to know about a game: which process to wait for and where its replays land.</summary>
public sealed record GameDefinition(string Name, string ProcessName, string ReplayFolder, string ReplayFilter);
