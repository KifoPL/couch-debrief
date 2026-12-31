using System.Globalization;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Made-up games for the 15-game goal: older 2v2 games, then the goal's own.</summary>
static class GoalFixture
{
    public static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    public static readonly DateTime Start = new(2026, 12, 11, 18, 0, 0);
    public const string Dc = "double_commits", Accuracy = "shot_accuracy", Boost = "pct_zero_boost";

    /// <summary>How the 15 games go. Lucky: better by enough, but luck does that too often.</summary>
    public enum Story { Improved, Lucky, Same, Worse, Accuracy }

    public static RocketLeagueMetrics Game(DateTime at, bool win, double dc, double shots = 2, double missed = 1, double boost = 10, int length = 312,
        int teamSize = 2, double mateShare = 1)
    {
        var minutes = length / 60.0;
        var players = new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["Kestrel"] = new Dictionary<string, double>
            {
                ["team"] = 0, ["minutes"] = minutes, ["goals"] = win ? 1 : 0, ["shots"] = shots, ["saves"] = win ? 1 : 2, ["assists"] = 0,
                ["shot_attempts"] = shots + missed, ["missed_shots"] = missed, ["double_commits"] = dc, ["dc_behind"] = Math.Round(dc * (win ? 0.4 : 0.35)),
                ["pct_zero_boost"] = boost, ["pct_last_man"] = 46,
            },
        };
        for (var i = 1; i < teamSize; i++)
            players[$"mate{i}"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = minutes * mateShare, ["shots"] = 2, ["missed_shots"] = 1 };
        for (var i = 0; i < teamSize; i++) players[$"opp-{at:MMddHHmm}{i}"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = minutes };
        return new()
        {
            File = $"{at:yyyyMMddHHmmss}-{teamSize}.replay", Date = at.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture), Map = "Stadium_P", Me = "Kestrel",
            Result = win ? "W" : "L", Score = win ? "3-1" : "1-3", LengthSeconds = length, TeamSize = teamSize, MyTeam = 0, Conceded = [], Overtime = false, Counting = RocketLeagueMetrics.CurrentCounting, Players = players,
        };
    }

    public static void Add(GameHistory h, params IEnumerable<RocketLeagueMetrics> games)
    {
        foreach (var g in games) h.Add(g, Dashboard.PlayedAt(g)!.Value.ToUniversalTime());
    }

    static readonly int[] WinDc = [1, 5, 2, 4, 3, 7, 2, 1, 4], LossDc = [8, 3, 6, 2, 5, 4, 10, 3, 5];

    public static GameHistory Before(int games = 34, int teamSize = 2)
    {
        var h = GameHistory.InMemory();
        for (var i = 0; i < games; i++)
        {
            var win = i % 7 is 0 or 2 or 3 or 5;
            var at = Start.AddDays(-1 - (games - 1 - i) / 3).AddHours(1.5 + i % 3 * 0.2);
            Add(h, Game(at, win, win ? WinDc[i % 9] : LossDc[i % 9], win ? 2 : 1 + i % 2, win ? 1 + i % 2 : 2, win ? 9 + i % 3 : 12 + i % 4, teamSize: teamSize));
        }
        return h;
    }

    static readonly bool[] Won = [true, false, true, true, false, true, false, true, true, false, false, true, true, false, true];
    static readonly DateTime[] When =
    [
        new(2026, 12, 11, 20, 7, 0), new(2026, 12, 11, 20, 16, 0), new(2026, 12, 11, 20, 25, 0), new(2026, 12, 12, 19, 2, 0), new(2026, 12, 12, 19, 11, 0),
        new(2026, 12, 13, 21, 5, 0), new(2026, 12, 13, 21, 14, 0), new(2026, 12, 14, 18, 40, 0), new(2026, 12, 14, 18, 49, 0), new(2026, 12, 15, 20, 31, 0),
        new(2026, 12, 15, 20, 40, 0), new(2026, 12, 16, 19, 22, 0), new(2026, 12, 17, 20, 3, 0), new(2026, 12, 17, 20, 13, 0), new(2026, 12, 17, 20, 23, 0),
    ];

    /// <summary>The goal's game number <paramref name="i"/> (0 to 14) in this story.</summary>
    public static RocketLeagueMetrics GoalGame(Story story, int i)
    {
        int[] dc = story switch
        {
            Story.Improved => [3, 5, 2, 3, 4, 2, 4, 1, 3, 4, 3, 2, 1, 3, 2],
            Story.Lucky => [2, 8, 4, 1, 6, 5, 8, 1, 3, 7, 4, 3, 1, 6, 2],
            Story.Worse => [6, 9, 4, 7, 8, 5, 10, 4, 6, 8, 7, 5, 6, 8, 5],
            _ => [3, 6, 4, 4, 5, 3, 7, 4, 3, 6, 5, 4, 5, 6, 3],
        };
        var better = story == Story.Accuracy;
        var win = Won[i];
        return Game(When[i], win, dc[i], better ? 3 + i % 2 : win ? 2 : 1 + i % 2, better ? 1 + i % 2 : win ? 1 + i % 2 : 2 + i % 2, win ? 10 : 13);
    }

    public static IEnumerable<RocketLeagueMetrics> GoalGames(int played, Story story = Story.Improved) => Enumerable.Range(0, played).Select(i => GoalGame(story, i));

    public static MainViewModel Vm(GameHistory history, Func<DateTime> clock, GoalStore? store = null, bool key = true,
        Func<Goal, CancellationToken, Task<string>>? ask = null, TimeSpan? timeout = null, Story story = Story.Improved, bool read = true)
    {
        var vm = new MainViewModel(key ? new Settings { AiModel = "x", AiKeyProtected = "x" } : new Settings())
        {
            History = history, Clock = clock, SavedGoal = store ?? GoalStore.InMemory(), HistoryRead = read, TakeTimeout = timeout ?? TimeSpan.FromSeconds(20),
            AskGoal = ask ?? ((_, _) => Task.FromResult("Your teammate's allowed to touch the ball now. Keep calling it.")),
            PlaySessions = [new(Now.AddMinutes(-41), Now.AddMinutes(-3))],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(GoalGame(story, int.Parse(path, CultureInfo.InvariantCulture))),
            AskCoach = (g, _, _) => Task.FromResult($"{g.Players[g.Me]["double_commits"]:0} double commits in that one. Call it before you go."),
        };
        vm.Refresh();
        return vm;
    }

    /// <summary>A window's view model with a goal on <paramref name="stat"/>, <paramref name="played"/> games in.</summary>
    public static MainViewModel Running(string stat = Dc, int played = 0, Story story = Story.Improved, GameHistory? history = null, GoalStore? store = null,
        bool key = true, Func<Goal, CancellationToken, Task<string>>? ask = null, TimeSpan? timeout = null)
    {
        history ??= Before();
        var clock = Start;
        var vm = Vm(history, () => clock, store, key, ask, timeout, story);
        vm.PickGoalCommand.Execute(stat);
        vm.StartGoalCommand.Execute(null);
        clock = Now;
        Add(history, GoalGames(played, story));
        vm.Refresh();
        return vm;
    }
}
