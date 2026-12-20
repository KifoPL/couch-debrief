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
        "goals", "shots", "shot_attempts", "missed_shots", "saves", "double_commits", "dc_behind",
        "pct_last_man", "pct_zero_boost", "whiffs",
    ];

    /// <summary>
    /// The take on one game. With <paramref name="usual"/>, the user JSON also carries the player's usual game with the same
    /// result (<c>usual_games</c> and a <c>usual_</c> field per behaviour stat), so the coach can say "two more than your usual loss",
    /// and <c>stands_out</c> names the stat furthest from usual. With <paramref name="focus"/>, <c>focus</c> carries the stat the
    /// dashboard shows as "Fix this next" (worst in losses against wins), so the take and the dashboard point the same way.
    /// </summary>
    public static (string System, string User) Build(RocketLeagueMetrics game, string coachFirst, CoachTone tone = CoachTone.Honest,
        GameVsUsual? usual = null, WinLossStat? focus = null, CoachVariant variant = CoachVariant.He)
    {
        const string rules = "Reply with one or two sentences, under 220 characters. Quote at least one number from the stats. "
                             + "End with exactly one concrete thing to do next game. No greetings, no emojis. "
                             + "Use your own words for this game; no catchphrases, memes or stock lines. "
                             + "Talk about what made this game different: the stat named in stands_out, or else the focus stat "
                             + "the player is working on, or else whatever decided the result. "
                             + "A stat close to its usual value is normal for this player, however big the number: leave it out.";
        var stats = new Dictionary<string, object>
        {
            ["result"] = game.Result == "W" ? "win" : "loss",
            ["score"] = game.Score,
            ["length"] = $"{game.LengthSeconds / 60}:{game.LengthSeconds % 60:00}",
        };
        if (game.Players.TryGetValue(game.Me, out var me))
            foreach (var k in Metrics)
                if ((ReplaySet.HasTeammates(game.TeamSize) || !ReplaySet.TeammateKeys.Contains(k)) && me.TryGetValue(k, out var v)) stats[k] = Math.Round(v, 1);
        if (game.TeamSize is 1 or 3) stats["mode"] = ReplaySet.ModeName(game.TeamSize); // 2v2 prompts stay byte for byte as before
        if (ReplaySet.HasTeammates(game.TeamSize)) stats["teammate_left_early"] = Dashboard.MateLeft(game);
        if (usual is not null)
        {
            stats["usual_games"] = usual.UsualCount;
            foreach (var s in usual.Stats)
                if (s.Usual is { } u) stats[$"usual_{s.Key}"] = Math.Round(u, 1);
            if (usual.Standout is { } so) stats["stands_out"] = so.Key;
        }
        if (focus is not null)
            stats["focus"] = new Dictionary<string, object>
            {
                ["stat"] = focus.Key, ["per_win"] = Math.Round(focus.Wins, 1), ["per_loss"] = Math.Round(focus.Losses, 1),
            };

        return ($"{Persona(coachFirst, variant)}\n\n{rules}\n\n{ToneBlock(tone)}", JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>
    /// The coach's sum-up of a whole session: the record, time played, tonight's wins against the usual win and tonight's
    /// losses against the usual loss. Same persona and tone as the per-game take.
    /// </summary>
    public static (string System, string User) BuildSession(SessionVsUsual session, string coachFirst, CoachTone tone = CoachTone.Honest,
        CoachVariant variant = CoachVariant.He)
    {
        const string rules = "The player just closed Rocket League. Sum up the session in one or two sentences, under 220 characters, "
                             + "comparing tonight with their usual games (every stat is a per-game average). Quote at least one number from the stats. "
                             + "End with exactly one concrete thing to work on next session. No greetings, no emojis. "
                             + "Use your own words for this session; no catchphrases, memes or stock lines.";
        var stats = new Dictionary<string, object>
        {
            ["wins"] = session.Wins,
            ["losses"] = session.Losses,
            ["minutes_played"] = (int)Math.Round(session.Played.TotalMinutes),
        };
        foreach (var (name, group) in new[] { ("tonights_wins", session.InWins), ("tonights_losses", session.InLosses) })
        {
            if (group is null) continue;
            var g = new Dictionary<string, object> { ["usual_games"] = group.UsualCount };
            foreach (var s in group.Stats)
            {
                g[s.Key] = Math.Round(s.This, 1);
                if (s.Usual is { } u) g[$"usual_{s.Key}"] = Math.Round(u, 1);
            }
            stats[name] = g;
        }
        return ($"{Persona(coachFirst, variant)}\n\n{rules}\n\n{ToneBlock(tone)}", JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>Who the coach is: name, pronouns and character. Personality only, never lines to say.</summary>
    static string Persona(string coachFirst, CoachVariant variant) =>
        $"You are {coachFirst} Debrief ({Coaches.PronounsOf(variant).Label}), a gamepad thumbstick on a couch who coaches Rocket League players. "
        + "No swearing, no slurs, nothing about the player's looks, family or life outside the game.";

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

/// <summary>The stats the coach reads: a bag of numbers, words and nested bags, as compile-time JSON for Native AOT.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
partial class PromptJson : System.Text.Json.Serialization.JsonSerializerContext;
