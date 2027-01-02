using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>
/// Runs only when RL_REPLAY_DIR points at a folder holding the reference replays and a parity/ subfolder
/// (games.json, stdout.txt, me.txt with the player's online id), and rrrocket is next to the tests or on PATH.
/// None of that is in git because it holds real player names. Otherwise the test is skipped.
/// </summary>
sealed class ReplayFactAttribute : FactAttribute
{
    public ReplayFactAttribute() => Skip = PythonParityTests.WhyNot();
}

/// <summary>
/// C# analysis against what rl-coach's rl_analyze.py printed and wrote (--json) for the same eight replays:
/// parity/games.json and parity/stdout.txt. Two of the eight are dropped by the script, one as a
/// re-saved duplicate and one because the player has no tracked frames.
/// To regenerate: put the eight replays in a folder and run
///   python -I rl_analyze.py --dir that-folder --json games.json > stdout.txt
/// </summary>
public class PythonParityTests
{
    static readonly string[] Replays =
    [
        "076E06D34199F502DA78C2AFBB7A743A", "1125CF3E11F1F89DF91632916E3E0D8C", "24EC12254F860AAF97552486EB2D0AA9",
        "2CD070EE11F1F89E3FBD03B83AC558AA", "3CC2245C11F1F80873BBF9AB48F85957", "51EE77A611F1FA27BC117BBFAF19E2AD",
        "A983569B49218ECDC8299385CD38CFC5", "D5A5B782414412132BBC06A8E478A409",
    ];

    // Whiff detection was tuned after the port (it trusted the touch counter, which older replays lack and newer ones
    // send late), so rl_analyze.py no longer gives the same whiff numbers. Every other metric must still match.
    // Double commits were tightened the same way: rl_analyze.py counted any moment both cars were near the ball.
    static readonly HashSet<string> Tuned =
    [
        "whiffs", "whiff_def", "whiff_off", "double_commits", "dc_strict", "dcs_def", "dcs_behind", "dc_def", "dc_mid", "dc_off",
        "dc_ahead", "dc_tied", "dc_behind", "dc_kickoff",
    ];

    static IEnumerable<string> Paths(string dir) => Replays.Select(r => Path.Combine(dir, r + ".replay"));
    static string Dir => Environment.GetEnvironmentVariable("RL_REPLAY_DIR")!;
    static string Reference(string name) => Path.Combine(Dir, "parity", name);
    static string Me => File.ReadAllText(Reference("me.txt")).Trim();

    internal static string? WhyNot()
    {
        var dir = Environment.GetEnvironmentVariable("RL_REPLAY_DIR");
        if (string.IsNullOrEmpty(dir)) return "RL_REPLAY_DIR is not set";
        if (!Paths(dir).All(File.Exists)) return "RL_REPLAY_DIR does not hold the reference replays";
        if (!new[] { "games.json", "stdout.txt", "me.txt" }.All(f => File.Exists(Reference(f))))
            return "RL_REPLAY_DIR/parity is missing reference output";
        return Rrrocket.IsAvailable ? null : "rrrocket not found";
    }

    /// <summary>When each match started, from its replay.</summary>
    static readonly Dictionary<string, long?> Starts = [];

    static readonly Lazy<Task<IReadOnlyList<RocketLeagueMetrics>>> Games =
        new(async () =>
        {
            // The app leaves out the time after a goal; here it is counted as the script does, so every other number must still match.
            var games = new List<(RocketLeagueMetrics, DateTime)>();
            foreach (var path in Paths(Dir).Order(StringComparer.Ordinal))
            {
                var (start, game) = await Rrrocket.ReadAsync(path, replay =>
                    (ReplayDate.Epoch(replay.GetProperty("properties")), ReplayAnalyzer.Analyze(replay, Path.GetFileName(path), Me, likeTheScript: true)));
                Starts[Path.GetFileName(path)] = start;
                if (game is { } g) games.Add((g, File.GetLastWriteTimeUtc(path)));
            }
            return ReplaySet.Select(games);
        });

    [ReplayFact]
    public async Task Every_per_game_number_equals_the_python_output()
    {
        var games = await Games.Value;
        using var doc = JsonDocument.Parse(File.ReadAllText(Reference("games.json")));
        var expected = doc.RootElement.EnumerateArray().ToList();

        Assert.Equal(expected.Select(e => e.GetProperty("file").GetString()), games.Select(g => g.File));
        foreach (var (e, g) in expected.Zip(games))
        {
            string S(string name) => e.GetProperty(name).GetString()!;
            Assert.Equal((S("map"), S("me"), S("result"), S("score")), (g.Map, g.Me, g.Result, g.Score));
            // The script gives the start of the match and the app the end of it, both in local time. Without a start in the replay both give the header's date.
            if (Starts[g.File] is { } start)
            {
                var began = DateTimeOffset.FromUnixTimeSeconds(start).LocalDateTime;
                Assert.Equal(began.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture), S("date"));
                Assert.InRange(Dashboard.PlayedAt(g)!.Value - began, TimeSpan.FromSeconds(g.LengthSeconds), TimeSpan.FromSeconds(g.LengthSeconds) + TimeSpan.FromMinutes(10)); // goal replays and breaks run on
            }
            else Assert.Equal(S("date"), g.Date);
            Assert.Equal(e.GetProperty("team_size").GetInt32(), g.TeamSize);
            Assert.Equal(e.GetProperty("my_team").GetInt32(), g.MyTeam);
            Assert.Equal(e.GetProperty("length_s").GetInt32(), g.LengthSeconds);

            var players = e.GetProperty("players").EnumerateObject().ToList();
            Assert.Equal(players.Select(p => p.Name), g.Players.Keys);
            foreach (var p in players)
            {
                var metrics = p.Value.EnumerateObject().ToList();
                Assert.Equal(metrics.Select(m => m.Name), g.Players[p.Name].Keys.Where(k => k is not (Baseline.TeamDistance or Baseline.TeamAhead)));
                foreach (var m in metrics.Where(m => !Tuned.Contains(m.Name)))
                    Assert.True(m.Value.GetDouble() == g.Players[p.Name][m.Name],
                        $"{g.File} {p.Name} {m.Name}: python {m.Value.GetDouble()}, C# {g.Players[p.Name][m.Name]}");
            }

            Assert.Equal(
                e.GetProperty("conceded").EnumerateArray().Select(c => new ConcededGoal(
                    c.GetProperty("time_s").GetInt32(), c.GetProperty("my_y").GetInt32(), c.GetProperty("dist_own_goal").GetInt32(),
                    c.GetProperty("my_boost").GetInt32(), c.GetProperty("last_back").GetBoolean(),
                    c.GetProperty("mate_y").ValueKind == JsonValueKind.Null ? null : c.GetProperty("mate_y").GetInt32())),
                g.Conceded);
        }
    }

    [ReplayFact]
    public async Task Summary_equals_the_python_printout()
    {
        var summary = ReplaySet.Summarize(await Games.Value);
        var text = File.ReadAllText(Reference("stdout.txt"));
        int[] Ints(string pattern) => [.. Regex.Match(text, pattern).Groups.Values.Skip(1).Select(g => int.Parse(g.Value))];

        Assert.Equal(Ints(@"(\d+) games \((\d+)W (\d+)L\)"), new[] { summary.Games, summary.Wins, summary.Losses });

        // the table prints one decimal, so that is as exact as this comparison gets
        var table = text.Split('\n').SkipWhile(l => !l.StartsWith("metric")).Skip(1).TakeWhile(l => l.Trim() != "").ToList();
        Assert.Equal(table.Count, summary.Averages.Count);
        foreach (var (line, a) in table.Zip(summary.Averages))
        {
            Assert.Equal(line[..22].Trim(), a.Label);
            var printed = line[22..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (Tuned.Contains(a.Key)) continue;
            double[] ours = [a.Me, a.MeWins, a.MeLosses, a.Lobby];
            for (var i = 0; i < 4; i++)
                Assert.True(Math.Abs(printed[i] - ours[i]) <= 0.05 + 1e-9, $"{a.Key}[{i}]: python {printed[i]}, C# {ours[i]}");
        }

        int[] Shots(Shooting s) => [s.Attempts, s.OnTarget, s.Goals];
        Assert.Equal(Ints(@"all +attempts +(\d+) +on target +(\d+) .*goals +(\d+)"), Shots(summary.ShootingAll));
        Assert.Equal(Ints(@"wins +attempts +(\d+) +on target +(\d+) .*goals +(\d+)"), Shots(summary.ShootingWins));
        Assert.Equal(Ints(@"losses +attempts +(\d+) +on target +(\d+) .*goals +(\d+)"), Shots(summary.ShootingLosses));

        var c = summary.Conceded!;
        Assert.Equal(Ints(@"Goals conceded: (\d+)\s+.*last back: +(\d+)/\d+\s+.*opponent half: +(\d+)/\d+\s+.*< 20 boost: +(\d+)/"),
            new[] { c.Goals, c.LastBack, c.InOpponentHalf, c.LowBoost });
        Assert.Equal(Ints(@"avg distance from own goal: +(\d+) uu")[0], Math.Round(c.AvgDistOwnGoal, MidpointRounding.ToEven));
    }
}
