using System.Globalization;
using System.Text.Json;

namespace CouchDebrief.RocketLeague;

/// <summary>
/// The date in a replay's header does not name its time zone. Newer replays also carry when the match started, in seconds since 1970, which is
/// always UTC. A match ends after it started and within <see cref="Longest"/>, so that says how the date is to be read.
/// </summary>
public static class ReplayDate
{
    const string Format = "yyyy-MM-dd HH-mm-ss";
    /// <summary>Longer than a match with overtime and its goal replays, shorter than the smallest UTC offset in use (an hour).</summary>
    static readonly TimeSpan Longest = TimeSpan.FromMinutes(45), Early = TimeSpan.FromMinutes(2);

    /// <summary>The header date in local time: as it is when that fits the match's start, moved when only UTC does, and as it is when nothing tells.</summary>
    public static string Local(string date, long? startEpoch, TimeZoneInfo zone)
    {
        if (startEpoch is not (> 0 and < 32_503_680_000) // the year 3000
            || !DateTime.TryParseExact(date, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return date;
        var start = DateTimeOffset.FromUnixTimeSeconds(startEpoch.Value).UtcDateTime;
        if (Fits(at - TimeZoneInfo.ConvertTimeFromUtc(start, zone)) || !Fits(at - start)) return date;
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone).ToString(Format, CultureInfo.InvariantCulture);

        static bool Fits(TimeSpan sinceStart) => sinceStart >= -Early && sinceStart <= Longest;
    }

    /// <summary>When the match started, or null in a replay from before this was in the header. rrrocket writes 64-bit numbers as text.</summary>
    public static long? Epoch(JsonElement header) => !header.TryGetProperty("MatchStartEpoch", out var e) ? null
        : e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n) ? n
        : e.ValueKind == JsonValueKind.String && long.TryParse(e.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : null;
}
