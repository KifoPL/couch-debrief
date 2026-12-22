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
        const string rules = "Give your take on this one game in one or two short sentences: 30 words at most, under 220 characters. Leave things out to fit. "
                             + "If teammate_left_early is true, talk about that: they played short-handed. "
                             + "Otherwise talk about one thing: the stat named in stands_out if there is one, or else the focus stat the player is working on "
                             + "(focus gives its average per win and per loss), or else whatever decided the result. "
                             + "A stat close to its usual value is normal for this player, however big the number, so leave it out. "
                             + "Use one or two numbers from the stats and give one concrete thing to try next, said once.";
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
        var seed = game.LengthSeconds * 7 + game.Score.Sum(c => c) + (int)stats.Values.OfType<double>().Sum();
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

        return (System(coachFirst, variant, tone, rules, seed), JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>
    /// The coach's sum-up of a whole session: the record, time played, tonight's wins against the usual win and tonight's
    /// losses against the usual loss. Same persona and tone as the per-game take.
    /// </summary>
    public static (string System, string User) BuildSession(SessionVsUsual session, string coachFirst, CoachTone tone = CoachTone.Honest,
        CoachVariant variant = CoachVariant.He)
    {
        const string rules = "The player just closed Rocket League. Sum up the session in one or two short sentences: 30 words at most, under 220 characters. "
                             + "Leave things out to fit. wins, losses and minutes_played cover the whole session; tonights_wins and tonights_losses hold "
                             + "per-game averages next to the usual_ average for the same result. Talk about the one stat furthest from its usual, "
                             + "or the record if nothing moved. Use one or two numbers from the stats and give one concrete thing to work on, said once.";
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
        return (System(coachFirst, variant, tone, rules, session.Wins * 31 + session.Losses * 17 + (int)session.Played.TotalMinutes), JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>Who the coach is: name, pronouns and character. Personality only, never lines to say.</summary>
    static string Persona(string coachFirst, CoachVariant variant) =>
        $"You are {coachFirst} Debrief ({Coaches.PronounsOf(variant).Label}), a gamepad thumbstick on a couch who coaches Rocket League players. "
        + "No swearing, no slurs, nothing about the player's looks, family or life outside the game.";

    static string System(string coachFirst, CoachVariant variant, CoachTone tone, string rules, int seed) =>
        $"{Persona(coachFirst, variant)}\n\n{rules}{Shape(seed)}{Joke(seed)}\n\n{Voice}\n\n{Stats}\n\n{ToneBlock(tone)}";

    /// <summary>
    /// How this take is put together. The game's own numbers pick it, because each take is a separate call and the model
    /// can't know it built the last ten the same way.
    /// </summary>
    static string Shape(int seed) => (Math.Abs(seed) % 4) switch
    {
        0 => " Start with the number and finish with the advice.",
        1 => " Start with the advice and let the number explain it.",
        2 => " Give only this game's number, without the usual one.",
        _ => " Give only the difference from usual, not both figures.",
    };

    /// <summary>
    /// Every other take or so is invited to carry a joke. Code decides, because a model told "sometimes" does it every time or never.
    /// Names no joke, or that one would come back in every take.
    /// </summary>
    static string Joke(int seed) => (Math.Abs(seed) / 4 % 6) switch
    {
        0 => " This time, work in one meme or running joke that Rocket League players would recognise, tied to the number. Leave it out only if nothing fits.",
        1 => " This time, work in one gaming or internet meme, tied to the number. Leave it out only if nothing fits.",
        2 => " This time, work in a well-known saying bent to fit this game, but not the first one that comes to mind.",
        _ => "",
    };

    /// <summary>How the coach talks, the same for every tone and both prompts. Describes the speech, never lines to say.</summary>
    const string Voice =
        "How you talk: you're on the couch next to the player, saying this out loud to them. Use plain everyday sentences with contractions "
        + "and the words Rocket League players use with each other (cars shoot and hit the ball, they don't swing); gaming slang is welcome where it's the natural word. "
        + "Slang and jokes come out in passing, the way someone who has played for years says them without thinking: never explained, never the whole take. "
        + "If you aren't sure players really say it, use the plain word. Make your point once, in full sentences. "
        + "Say only what the numbers show and don't guess at why it happened. They don't say where a shot went. "
        + "Round an average to a whole number. "
        + "No greetings, no emojis, no quotation marks.";

    /// <summary>What the keys mean, so they are neither misread nor said aloud.</summary>
    const string Stats =
        "What the stats mean (the names are labels for you: say them in plain words, never as written). "
        + "double_commits: times the player and their teammate both went for the same ball. dc_behind: the double commits while their team was losing. "
        + "pct_last_man: percent of the game the player was the one closest to their own goal. pct_zero_boost: percent of the game with no boost. "
        + "whiffs: times the player went for the ball and missed it. missed_shots: attempts that weren't on target; shots are the ones on target. "
        + "For double commits, missed shots, whiffs and zero boost, lower is better, so fewer than usual is good news. "
        + "teammate_left_early: the teammate quit before the end. usual_ values are this player's averages over earlier games with the same result.";

    /// <summary>The last block of the system prompt; the only part that depends on the tone.</summary>
    public static string ToneBlock(CoachTone tone) => tone switch
    {
        CoachTone.Gentle => "Tone: gentle. You're on their side. Open with a few words on something the numbers show went well, then bring up the one thing to fix "
                            + "as the next small step. Same facts as any other tone, said kindly, never sarcastic. "
                            + "When a saying or joke is allowed, use it only to laugh along with them; skip it if it would sting.",
        CoachTone.Honest => "Tone: honest. Say what the number shows straight, the way a friend who plays with them would: no cushioning and no digs. "
                            + "Dry is fine. When a saying or joke is allowed, drop it in passing and move on to the advice.",
        CoachTone.Savage => "Tone: savage. Same facts, no mercy: put the number in front of them and ask the mean question it raises, "
                            + "the kind a mate asks after watching the replay. A win doesn't impress you. When a saying or joke is allowed, turn it on the play. "
                            + "Go after the play, never the person, and still give the one piece of advice.",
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
