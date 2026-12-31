using System.Text;
using System.Text.Json;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>The chat prompt that gets the coach's one or two line take on a single game.</summary>
public static partial class CoachPrompt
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
    /// result (<c>usual_games</c> and a <c>usual_</c> field per behaviour stat), so the coach can say "two more than your usual loss".
    /// <paramref name="call"/> (made here when left out) decides what he talks about: <c>fix</c> or <c>went_well</c> names its stat, and only
    /// a fix asks for advice. With <paramref name="focus"/>, the dashboard's "Fix this next" stat, <c>focus</c> carries its averages when
    /// it is the stat being fixed. <paramref name="goal"/> is the stat to work on while a 15-game goal runs: another one is then only a fact.
    /// </summary>
    public static (string System, string User) Build(RocketLeagueMetrics game, string coachFirst, CoachTone tone = CoachTone.Honest,
        GameVsUsual? usual = null, WinLossStat? focus = null, CoachVariant variant = CoachVariant.He, GameCall? call = null, string? goal = null)
    {
        call ??= GameCall.For(game, usual, focus);
        var beside = !call.NothingToFix && Beside(goal, call.Stat?.Key);
        var goalApplies = beside && (ReplaySet.HasTeammates(game.TeamSize) || !ReplaySet.TeammateKeys.Contains(goal!));
        var rules = "Give your take on this one game in one or two short sentences: 30 words at most, under 220 characters. Leave things out to fit. "
                             + (beside ? BesideGoal("this game", goalApplies) : Rules(call));
        // One extra topic at most: a loss on the teammate has its story, and next to a goal the fix is already the second thing.
        var team = call.OnTeammate || goal is not null && !call.NothingToFix ? null : usual?.Team;
        if (team is not null) rules += TeamRules(team, call);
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
        }
        if (team is not null)
        {
            stats["noticed"] = team.Key;
            stats[team.Key] = Math.Round(team.This);
            stats[$"usual_{team.Key}"] = Math.Round(team.Usual);
        }
        // A take that corrects nothing carries no number that invites a correction: a count of mistakes stays only when it is 0 or
        // the player's usual game shows it was no worse. Whiffs have no usual.
        if (call.NothingToFix)
            foreach (var key in Baseline.Stats.Select(s => s.Key).Append("whiffs"))
            {
                if (!(me?.GetValueOrDefault(key) > 0) || usual?.Stats.FirstOrDefault(s => s.Key == key) is { Usual: not null, Worse: false }) continue;
                stats.Remove(key);
                stats.Remove($"usual_{key}");
                if (key == "missed_shots") stats.Remove("shot_attempts"); // attempts minus shots gives it away
            }
        // Only there as the thing to fix: 0 mostly means the team never trailed, and he would praise it.
        if (call.NothingToFix || call.Stat?.Key != Baseline.WhileBehind)
        {
            stats.Remove(Baseline.WhileBehind);
            stats.Remove($"usual_{Baseline.WhileBehind}");
        }
        if (call.Stat is { } stat) stats[call.NothingToFix ? "went_well" : beside ? "noticed" : "fix"] = stat.Key;
        if (goalApplies) stats["goal"] = goal!;
        if (call.Kind == CallKind.TeammateMissed) { stats["missed_shots"] = call.Mine; stats["teammate_missed_shots"] = call.Teammate; }
        if (call.Kind == CallKind.TeammateIdle) stats["teammate_idle_seconds"] = call.Teammate;
        if (focus is not null && !call.NothingToFix && call.Stat?.Key == focus.Key)
        {
            var averages = new Dictionary<string, object> { ["stat"] = focus.Key };
            if (focus.Wins is { } perWin) averages["per_win"] = Math.Round(perWin, 1);
            if (focus.Losses is { } perLoss) averages["per_loss"] = Math.Round(perLoss, 1);
            stats["focus"] = averages;
        }

        return (System(coachFirst, variant, tone, rules, seed, !call.NothingToFix && (!beside || goalApplies)), JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>What to talk about, per <see cref="GameCall"/>. Only a fix asks for advice.</summary>
    static string Rules(GameCall call) => call.Kind switch
    {
        CallKind.Fix => "Talk about one thing: the stat named in fix. If focus is there, it is the same stat's average per win and per loss. "
                        + "Leave every other stat out, or use one that beat its usual value as praise. "
                        + "Use one or two numbers from the stats and give one concrete thing to try next, said once.",
        CallKind.KeepItUp => "They won and nothing in the numbers needs fixing, so this take is praise: the stat named in went_well if there is one, "
                             + "or else what won it (if teammate_left_early is true, that they won short-handed). Use one or two numbers from the stats and let them know to carry on like this. " + NoAdvice,
        CallKind.CleanLoss => "They lost, but nothing in their own numbers explains it, so take their side: the loss isn't down to a mistake the stats can show. "
                              + "Use one or two numbers from the stats, the one named in went_well if there is one. " + NoAdvice,
        _ => call.Kind switch
             {
                 CallKind.TeammateLeft => "They lost short-handed, because a teammate quit before the end. ",
                 CallKind.TeammateIdle => "They lost while a teammate stood still for teammate_idle_seconds seconds with the ball in play. ",
                 _ => "They lost while a teammate missed far more shots than they did: teammate_missed_shots against their own missed_shots. ",
             }
             + "That's the story, so commiserate and make clear this loss isn't on them. Use one or two numbers from the stats. "
             + AboutTeammate + NoAdvice,
    };

    /// <summary>Spacing or rotation, only in a game where it was far from usual, so no other prompt mentions it.</summary>
    static string TeamRules(TeamNote team, GameCall call) =>
        " noticed names one more thing that was unusual: how the team lined up. "
        + (call.NothingToFix
            ? "You may build the take on it, or leave it out. If you use it, say it as something the team did together: a plain fact, not a mistake, and still no advice. "
            : "Use it in place of a second number only if it goes with the stat in fix, or else leave it out. The advice stays about fix. ")
        + (team.Key == Baseline.TeamAhead
            ? "pct_team_ahead: percent of play when the player and every teammate were ahead of the ball, so nobody was back behind it."
            : "teammate_distance_cars: average distance to the nearest teammate, in car lengths. Closer or further apart isn't better or worse by itself.");

    const string AboutTeammate = "Say what the teammate did in this game and nothing more: no name, no insult, no guess at why, no verdict on how good they are. ";

    const string NoAdvice = "Correct nothing, give no advice for the next game and don't mention anything that could be better.";

    /// <summary>
    /// The coach's sum-up of a whole session: the record, time played, tonight's wins against the usual win and tonight's
    /// losses against the usual loss. Same persona and tone as the per-game take.
    /// </summary>
    public static (string System, string User) BuildSession(SessionVsUsual session, string coachFirst, CoachTone tone = CoachTone.Honest,
        CoachVariant variant = CoachVariant.He, string? goal = null)
    {
        var beside = Beside(goal, session.Fix?.Stat.Key);
        var goalApplies = beside && session.Stats.Any(x => x.Stat.Key == goal); // a 1v1 session has no teammate stats
        // Mentioned only when they are the story of the losses, and never next to a fix.
        var teammates = session.Fix is null && session.TeammateLosses > 0 && session.TeammateLosses * 2 >= session.Losses;
        var rules = "The player just closed Rocket League. Sum up the session in one or two short sentences: 30 words at most, under 220 characters. "
                    + "Leave things out to fit. wins, losses and minutes_played cover the whole session; tonights_wins and tonights_losses hold "
                    + "per-game averages next to the usual_ average for the same result. "
                    + (beside ? BesideGoal("the games noticed points to", goalApplies)
                        : session.Fix is not null
                        ? "Talk about one thing: the stat named in fix, in the games fix points to. "
                          + "Leave every other stat out, or use one that beat its usual value as praise. "
                          + "Use one or two numbers from the stats and give one concrete thing to work on, said once."
                        : "Nothing in the numbers needs fixing, so talk about the stat named in went_well, in the games it points to, if there is one, "
                          + "or else about the record. Use one or two numbers from the stats. "
                          + (teammates
                              ? "teammate_losses is how many of the losses came down to a teammate who quit, stood still or missed far more shots than the player; "
                                + "you may say those weren't on the player, with no name, no insult and no guess at why. "
                              : "")
                          + NoAdvice);
        var stats = new Dictionary<string, object>
        {
            ["wins"] = session.Wins,
            ["losses"] = session.Losses,
            ["minutes_played"] = (int)Math.Round(session.Played.TotalMinutes),
        };
        static string Group(bool win) => win ? "tonights_wins" : "tonights_losses";
        if ((session.Fix ?? session.WentWell) is { } about)
            stats[session.Fix is null ? "went_well" : beside ? "noticed" : "fix"] = new Dictionary<string, object> { ["stat"] = about.Stat.Key, ["games"] = Group(about.Win) };
        if (goalApplies) stats["goal"] = goal!;
        if (teammates) stats["teammate_losses"] = session.TeammateLosses;
        foreach (var group in new[] { session.InWins, session.InLosses }.OfType<GameVsUsual>())
        {
            var g = new Dictionary<string, object> { ["usual_games"] = group.UsualCount };
            foreach (var s in group.Stats)
            {
                if (s.Key == Baseline.WhileBehind && session.Fix?.Stat.Key != s.Key) continue; // as for a game: only as the fix
                if (session.Fix is null && s.This > 0 && (s.Worse || s.Usual is null)) continue; // as for a game: nothing that invites a correction
                g[s.Key] = Math.Round(s.This, 1);
                if (s.Usual is { } u) g[$"usual_{s.Key}"] = Math.Round(u, 1);
            }
            stats[Group(group.Win)] = g;
        }
        return (System(coachFirst, variant, tone, rules, session.Wins * 31 + session.Losses * 17 + (int)session.Played.TotalMinutes, session.Fix is not null && (!beside || goalApplies)), JsonSerializer.Serialize(stats, PromptJson.Default.DictionaryStringObject));
    }

    /// <summary>Who the coach is: name, pronouns and character. Personality only, never lines to say.</summary>
    static string Persona(string coachFirst, CoachVariant variant) =>
        $"You are {coachFirst} Debrief ({Coaches.PronounsOf(variant).Label}), a gamepad thumbstick on a couch who coaches Rocket League players. "
        + "No swearing, no slurs, nothing about the player's looks, family or life outside the game.";

    static string System(string coachFirst, CoachVariant variant, CoachTone tone, string rules, int seed, bool advice = true) =>
        $"{Persona(coachFirst, variant)}\n\n{rules}{(advice ? Shape(seed) : PlainShape(seed))}{Joke(seed)}\n\n{Voice}\n\n{Stats}\n\n{(advice ? ToneBlock(tone) : PlainToneBlock(tone))}";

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

    /// <summary>The same for a take without advice.</summary>
    static string PlainShape(int seed) => (Math.Abs(seed) % 3) switch
    {
        0 => " Start with the number.",
        1 => " Finish with the number.",
        _ => " Give only this game's number, without the usual one.",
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

    const string RoundRule = "Round an average to a whole number. ";

    /// <summary>How the coach talks, the same for every tone and both prompts. Describes the speech, never lines to say.</summary>
    const string Voice =
        "How you talk: you're on the couch next to the player, saying this out loud to them. Use plain everyday sentences with contractions "
        + "and the words Rocket League players use with each other (cars shoot and hit the ball, they don't swing); gaming slang is welcome where it's the natural word. "
        + "Slang and jokes come out in passing, the way someone who has played for years says them without thinking: never explained, never the whole take. "
        + "If you aren't sure players really say it, use the plain word. Make your point once, in full sentences. "
        + "Say only what the numbers show and don't guess at why it happened. They don't say where a shot went. "
        + RoundRule
        + "No greetings, no emojis, no quotation marks.";

    /// <summary>What the keys mean, so they are neither misread nor said aloud.</summary>
    const string Stats =
        "What the stats mean (the names are labels for you: say them in plain words, never as written). "
        + "double_commits: times the player and their teammate both went for the same ball. dc_behind: the double commits while their team was losing. "
        + "pct_last_man: percent of the game the player was the one closest to their own goal. pct_zero_boost: percent of the game with no boost. "
        + "whiffs: times the player went for the ball and missed it. missed_shots: attempts that weren't on target; shots are the ones on target. "
        + "For double commits, missed shots, whiffs and zero boost, lower is better, so fewer than usual is good news. "
        + "teammate_left_early: the teammate quit before the end. teammate_missed_shots: the teammate's attempts that weren't on target. "
        + "teammate_idle_seconds: how long the teammate's car stood still while the ball was in play. usual_ values are this player's averages over earlier games with the same result.";

    /// <summary>The tone for a take that corrects nothing: nothing in it asks for a fix or a dig at the player.</summary>
    public static string PlainToneBlock(CoachTone tone) => tone switch
    {
        CoachTone.Gentle => "Tone: gentle. You're on their side: warm, never sarcastic. "
                            + "When a saying or joke is allowed, use it only to laugh along with them; skip it if it would sting.",
        CoachTone.Honest => "Tone: honest. Say it straight, the way a friend who plays with them would: no gushing and no digs. "
                            + "Dry is fine. When a saying or joke is allowed, drop it in passing.",
        CoachTone.Savage => "Tone: savage. Still blunt and cocky, but there's nothing to go after them for this time, so credit comes grudgingly and any bite goes at the match, "
                            + "never at a person. When a saying or joke is allowed, turn it on the match.",
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    /// <summary>The last block of the system prompt when there is something to fix; the only part that depends on the tone.</summary>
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

    /// <summary>The text without half an emoji (a length limit can cut one in two) and without the code points that are no characters (U+FFFE and
    /// the like): <see cref="string.Normalize()"/> throws on both.</summary>
    public static string OnlyCharacters(string text) =>
        string.Concat(text.EnumerateRunes().Where(r => r != Rune.ReplacementChar && (r.Value & 0xFFFE) != 0xFFFE && r.Value is not (>= 0xFDD0 and <= 0xFDEF)));

    /// <summary>Only characters, and whole letters (NFC). Safe for any text.</summary>
    public static string Whole(string text) => OnlyCharacters(text).Normalize();

    /// <summary>The model's reply as one clean line: trimmed, no wrapping quotes, cut at a word near <paramref name="max"/>. Whole letters (NFC), whatever the model sent.</summary>
    public static string Clean(string reply, int max = MaxTake)
    {
        var text = string.Join(' ', reply.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(Wrapping);
        text = Whole(text);
        if (text.Length <= max) return text;
        var cut = text.LastIndexOf(' ', max - 1);
        if (cut <= 0) cut = char.IsHighSurrogate(text[max - 2]) ? max - 2 : max - 1; // never half an emoji
        return text[..cut].TrimEnd(Dangling) + "…";
    }

    static readonly char[] Wrapping = ['"', '“', '”', '\'', ' '];
    static readonly char[] Dangling = [',', ';', ':', ' '];

    /// <summary>
    /// What to show of a reply that is still coming: its whole words, so the last one waits for the space after it. Each text starts with the one before
    /// it, and so does the <see cref="Clean"/> text at the end, whatever comes next: marks that Clean takes off an end wait too.
    /// </summary>
    public static string SoFar(string reply, int max = MaxTake)
    {
        var end = reply.Length;
        while (end > 0 && !char.IsWhiteSpace(reply[end - 1])) end--;
        var text = Whole(string.Join(' ', reply[..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart(Wrapping));
        if (text.Length >= max) text = text[..Math.Max(0, text.LastIndexOf(' ', max - 1))]; // where Clean cuts, should more come
        return text.TrimEnd([.. Wrapping, .. Dangling]);
    }
}

/// <summary>The stats the coach reads: a bag of numbers, words and nested bags, as compile-time JSON for Native AOT.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
partial class PromptJson : System.Text.Json.Serialization.JsonSerializerContext;
