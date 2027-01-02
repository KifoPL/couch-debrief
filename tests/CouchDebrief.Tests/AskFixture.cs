using System.Globalization;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Made-up games and answers for the questions to the coach: a session of two wins and a loss, and two weeks before it.</summary>
static class AskFixture
{
    public static readonly DateTime Now = new(2026, 12, 17, 20, 48, 0);
    public const string Name = "Kestrel";

    public const string PolishTake = "Dwie wygrane, a na końcu porażka: sześć razy poszliście we dwóch do tej samej piłki. Źle to wyglądało. Następnym razem musisz krzyknąć „moja”, zanim ruszysz.";
    public const string GoalsAgainst = "Where was I on the goals against?", OnMe = "So how many of those were on me?", Who = "Who scored the second one?",
        Week = "Am I better than last week, and what changed the most?",
        Polish = "Czy w tym tygodniu gram lepiej niż w zeszłym i co powinienem poprawić w obronie, jeśli ciągle tracę gole, kiedy jestem ostatni z tyłu?";

    /// <summary>What an AI could say.</summary>
    static readonly Dictionary<string, string> Answers = new()
    {
        [GoalsAgainst] = "At 0:41 you were last back in midfield with 8 boost. At 2:13 you were up in their third and your teammate was home alone. At 3:34 you were last back in your own goalmouth with 12 boost. At 4:57 you were in your own third with your teammate behind you.",
        [OnMe] = "I can't pin a goal on anyone from this. You were last back for two of the four, and you had 12 boost or less both times. That's the part you can change.",
        [Who] = "The replay doesn't tell me who scored. I only know it went in at 2:13, while you were in their third and your teammate was back.",
        [Week] = "Yes, a bit. You're 14 and 9 this week, and you were 9 and 7 the week before. The biggest change is your shooting: 55% of your shots are on target now, up from 42%. Double commits came down in your wins, from 3 a game to 2. In your losses they barely moved: you still make 5, and it was 6 last week. Boost is the same as before, empty for 10% of the game when you win and 14% when you lose. So the shooting got better and the double commits are still there.",
        [Polish] = "Tak, trochę lepiej. W tym tygodniu masz 14 wygranych i 9 porażek, tydzień wcześniej było 9 i 7, a celność strzałów wzrosła z 42% do 55%. W obronie widzę jedno: w dzisiejszej porażce przy dwóch z czterech goli byłeś ostatni z tyłu i miałeś najwyżej 12 boosta. Zanim zostaniesz sam z tyłu, zbierz małe pady po drodze. Czy tak jest w każdym meczu, tego nie powiem, bo dokładne gole znam tylko z tej sesji.",
    };
    public static string Answer(string question) => Answers.GetValueOrDefault(question, "Double commits.");

    public static RocketLeagueMetrics Game(DateTime at, bool win, string score, double dc = 2, double shots = 2, double missed = 1, double boost = 10, double cars = 20, double ahead = 12, ConcededMoment[]? goals = null)
    {
        var players = new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            [Name] = new Dictionary<string, double>
            {
                ["team"] = 0, ["minutes"] = 5.2, ["goals"] = win ? 1 : 0, ["shots"] = shots, ["saves"] = win ? 1 : 2, ["assists"] = win ? 1 : 0, ["shot_attempts"] = shots + missed,
                ["missed_shots"] = missed, ["double_commits"] = dc, ["dc_behind"] = Math.Round(dc * 0.35), ["pct_zero_boost"] = boost, ["pct_last_man"] = win ? 44 : 51,
                [Baseline.TeamDistance] = cars, [Baseline.TeamAhead] = ahead,
            },
            ["mate-name"] = new Dictionary<string, double> { ["team"] = 0, ["minutes"] = 5.2, ["shots"] = 2, ["missed_shots"] = 1 },
            [$"opp-{at:MMddHHmm}0"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = 5.2 }, [$"opp-{at:MMddHHmm}1"] = new Dictionary<string, double> { ["team"] = 1, ["minutes"] = 5.2 },
        };
        return new()
        {
            File = $"{at:yyyyMMddHHmmss}.replay", Date = at.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture), Map = "Stadium_P", Me = Name, Result = win ? "W" : "L", Score = score,
            LengthSeconds = 312, TeamSize = 2, MyTeam = 0, Conceded = [], ConcededMoments = goals ?? [], Overtime = false, Counting = RocketLeagueMetrics.CurrentCounting, Players = players,
        };
    }

    static ConcededMoment At(int t, int y, int dist, int boost, bool last, int? mate, bool known = true) => new(t, new(t, y, dist, boost, last, mate), known, StartFrame: t * 30);

    public static readonly RocketLeagueMetrics[] Tonight =
    [
        Game(new(2026, 12, 17, 20, 5, 0), true, "3-1", 2, 3, 1, 9, 22, 11, [At(188, -3100, 2300, 34, false, -4400)]),
        Game(new(2026, 12, 17, 20, 14, 0), true, "2-0", 1, 2, 1, 10, 24, 12),
        Game(new(2026, 12, 17, 20, 26, 0), false, "1-4", 6, 1, 2, 15, 17, 22,
            [At(41, -620, 4720, 8, true, 2410), At(133, 3120, 8310, 62, false, -3900), At(214, -4900, 540, 12, true, -2300), At(297, -2600, 2700, 0, false, -4000, known: false)]),
    ];

    static GameHistory History()
    {
        var h = GameHistory.InMemory();
        int[] winDc = [1, 3, 2, 2, 3, 4], lossDc = [6, 4, 5, 7, 3, 5];
        for (var i = 0; i < 36; i++)
        {
            var win = i % 7 is 0 or 2 or 3 or 5;
            var at = new DateTime(2026, 12, 16, 21, 0, 0).AddDays(-(i / 3)).AddMinutes(-9 * (i % 3));
            var old = i >= 18 ? 1 : 0; // the week before: a little more of everything bad
            h.Add(Game(at, win, win ? "3-1" : "1-3", (win ? winDc : lossDc)[i % 6] + old, win ? 2 : 1 + i % 2, (win ? 1 : 2) + old, (win ? 9 : 13) + i % 3, 20 + i % 4, 13 + i % 5), at.ToUniversalTime());
        }
        return h;
    }

    public static readonly Settings WithKey = new() { AiModel = "x", AiKeyProtected = "x", SaveReminderAsked = true };

    /// <summary>The window after the session (or between its matches), with every answer from <see cref="Answer"/>. Runs the saves to their end;
    /// the clock stands at <see cref="Now"/>, or goes on as <paramref name="then"/> says. A save named "now" is a match that just ended.</summary>
    public static MainViewModel Vm(bool running = false, Settings? settings = null, bool games = true, bool saved = true, string? take = null, Action? pump = null, TimeSpan? timeout = null, Action? openSettings = null, CopilotRuntime? runtime = null, Func<DateTime>? then = null, IDebriefStore? words = null, Action<string>? log = null)
    {
        var (clock, ready) = (Now, false);
        var vm = new MainViewModel(settings ?? WithKey)
        {
            History = games ? History() : GameHistory.InMemory(), HistoryRead = true, Clock = () => ready && then is not null ? then() : clock, Debriefs = words ?? new InMemoryDebriefStore(), OpenSettings = openSettings, Runtime = runtime ?? new(), TakeTimeout = timeout ?? TimeSpan.FromSeconds(20), Log = log ?? (_ => { }),
            GameStartedAt = DashboardFixture.Started(Now.AddMinutes(-49)),
            PlaySessions = games ? [new(Now.AddMinutes(-49), Now.AddMinutes(-2))] : [],
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(path == "now" ? Game(then?.Invoke() ?? clock, true, "2-1") : Tonight[int.Parse(path, CultureInfo.InvariantCulture)]),
            AskCoach = (g, _, _) => Task.FromResult(g.Result == "W" ? "You two hardly ever went for the same ball in this one. Keep calling it that early." : "6 double commits is a lot of you two going for the same ball. Call it before you go."),
            AskSession = (_, _, _) => Task.FromResult(take ?? "Two wins, then 6 double commits in the loss. Call the ball before you go for it."),
            AskQuestion = (q, _, _, _) => Task.FromResult(Answer(q)),
        };
        vm.Refresh();
        if (!games || !saved) { ready = true; return vm; }
        vm.GameRunning = true;
        for (var i = 0; i < Tonight.Length; i++)
        {
            clock = Dashboard.PlayedAt(Tonight[i])!.Value.AddMinutes(6);
            var saving = vm.OnReplaySaved(i.ToString(CultureInfo.InvariantCulture));
            while (!saving.IsCompleted) { pump?.Invoke(); Thread.Yield(); }
        }
        clock = Now;
        vm.GameRunning = running;
        vm.Refresh();
        ready = true;
        return vm;
    }
}
