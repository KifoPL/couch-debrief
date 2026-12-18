using System.Text.Json;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>The chat prompt that gets the coach's one or two line take on a single game.</summary>
public static class CoachPrompt
{
    /// <summary>Longest take shown; the prompt asks for less, this catches models that ignore it.</summary>
    public const int MaxTake = 220;

    static readonly string[] Metrics =
    [
        "goals", "shots", "shot_attempts", "missed_shots", "saves", "double_commits", "dc_strict", "dc_behind", "dc_def",
        "pct_last_man", "pct_zero_boost", "whiffs",
    ];

    public static (string System, string User) Build(RocketLeagueMetrics game, string coachFirst, CoachTone tone = CoachTone.Honest)
    {
        var persona = $"You are {coachFirst} Debrief, a gamepad thumbstick on a couch who coaches Rocket League players. "
                      + "No swearing, no slurs, nothing about the player's looks, family or life outside the game.";
        const string rules = "Reply with one or two sentences, under 220 characters. Quote at least one number from the stats. "
                             + "End with exactly one concrete thing to do next game. No greetings, no emojis. "
                             + "Use your own words for this game; no catchphrases, memes or stock lines.";
        var stats = new Dictionary<string, object>
        {
            ["result"] = game.Result == "W" ? "win" : "loss",
            ["score"] = game.Score,
            ["length"] = $"{game.LengthSeconds / 60}:{game.LengthSeconds % 60:00}",
        };
        if (game.Players.TryGetValue(game.Me, out var me))
            foreach (var k in Metrics)
                if (me.TryGetValue(k, out var v)) stats[k] = Math.Round(v, 1);
        stats["teammate_left_early"] = Dashboard.MateLeft(game);

        return ($"{persona}\n\n{rules}\n\n{ToneBlock(tone)}", JsonSerializer.Serialize(stats));
    }

    /// <summary>The last block of the system prompt; the only part that depends on the tone.</summary>
    public static string ToneBlock(CoachTone tone) => tone switch
    {
        CoachTone.Gentle => "Tone: gentle. You are their biggest fan: warm, encouraging, proud of anything that went right. "
                            + "Treat the mistake as a small step and the fix as an easy win. Never sarcastic.",
        CoachTone.Honest => "Tone: honest. Dry and teasing, never mean. Say what went wrong plainly, the way a friend on the couch would.",
        CoachTone.Savage => "Tone: savage. You are a ruthless rival on the couch: sarcastic, merciless about every mistake, "
                            + "unimpressed even by a win. Mock the play, not the person.",
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    /// <summary>The model's reply as one clean line: trimmed, no wrapping quotes, cut at a word near <see cref="MaxTake"/>.</summary>
    public static string Clean(string reply)
    {
        var text = string.Join(' ', reply.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('"', '“', '”', '\'', ' ');
        if (text.Length <= MaxTake) return text;
        var cut = text.LastIndexOf(' ', MaxTake - 1);
        return text[..(cut > 0 ? cut : MaxTake - 1)].TrimEnd(',', ';', ':', ' ') + "…";
    }
}
