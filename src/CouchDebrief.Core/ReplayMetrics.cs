namespace CouchDebrief.Core;

/// <summary>
/// One analysed replay, in a shape that does not care which game it came from:
/// who played, how it ended, and a bag of named numbers per player.
/// </summary>
public record ReplayMetrics
{
    public required string File { get; init; }
    public required string Date { get; init; }
    public required string Map { get; init; }
    /// <summary>The player being coached; a key of <see cref="Players"/> when they were tracked.</summary>
    public required string Me { get; init; }
    /// <summary>The key of the player this was read for (Settings.PlayerId at the time); null in older caches.</summary>
    public string? PlayerId { get; init; }
    /// <summary>"W" or "L" from <see cref="Me"/>'s point of view.</summary>
    public required string Result { get; init; }
    public required string Score { get; init; }
    public required int LengthSeconds { get; init; }
    /// <summary>Player name -> metric name -> value.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Players { get; init; }
}
