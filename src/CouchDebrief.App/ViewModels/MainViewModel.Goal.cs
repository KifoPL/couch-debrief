using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

public enum GoalStage { Hidden, Offer, Declined, Running, Verdict }

/// <summary>One of the 15 on the bar.</summary>
public sealed record GoalStep(bool Played, bool Newest, string Tip);

public sealed partial class GoalChoice(GoalOption option, bool picked, bool suggested, string coach) : ObservableObject
{
    public string Key => option.Stat.Key;
    public string Aim => option.Stat.Aim;
    public string Now => $"{Goals.Format(option.Stat, option.Before)}{(option.Stat.Percent ? "" : " a game")} now";
    public bool Suggested => suggested;
    public string Tag => $"{coach}'s pick";
    [ObservableProperty] public partial bool Picked { get; set; } = picked;
}

/// <summary>The 15-game goal: the coach's offer, the bar while it runs, and his verdict. The rules are in <see cref="Goals"/>.</summary>
public partial class MainViewModel
{
    /// <summary>Asks the coach to word a verdict already decided; throws like <see cref="AskCoach"/>.</summary>
    public Func<Goal, CancellationToken, Task<string>>? AskGoal { get; init; }

    /// <summary>Where the current goal lives, across restarts in the app.</summary>
    public GoalStore SavedGoal { get; init; } = GoalStore.InMemory();

    Goal? Goal => SavedGoal.Goal;
    IReadOnlyList<GoalOption> _goalOptions = [];
    bool _goalDeclined; // not kept: the offer is back after a restart
    string? _goalPick; // null until the player picks one, so the offer follows "Fix this next"
    DateTime? _goalWording; // the start of the goal the coach is finding words for

    public IReadOnlyList<GoalChoice> GoalChoices { get; private set; } = [];
    public IReadOnlyList<GoalStep> GoalSteps { get; private set; } = [];
    [ObservableProperty] public partial bool GoalChoosing { get; set; }
    [ObservableProperty] public partial bool GoalEnding { get; set; }
    partial void OnGoalChoosingChanged(bool value) => NotifyGoal();
    partial void OnGoalEndingChanged(bool value) => NotifyGoal();

    /// <summary>The offer waits for the answer to "Start with Windows?": the dashboard asks one thing at a time.</summary>
    public GoalStage GoalStage => Goal is { } g ? g.Result is null ? GoalStage.Running : GoalStage.Verdict
        : SavedGoal.Unread || _goalOptions.Count == 0 || AskStartup ? GoalStage.Hidden : _goalDeclined ? GoalStage.Declined : GoalStage.Offer;

    /// <summary>False until a scan of the replay folder gets through, and again while a new one runs. The scan reads the newest games
    /// first, so a cancelled one leaves a gap.</summary>
    public bool HistoryRead { get; set; }

    /// <summary>Saved games still have to be read again, which waits until Rocket League is closed. Only a goal that needs them waits too.</summary>
    public bool RecountWaits { get; set; }
    /// <summary>Starts another scan of the replay folder. The app wires it.</summary>
    public Action? Rescan { get; init; }

    /// <summary>Goes on with the waiting games once the game is closed. The session's last replay is read first, or the scan would read it too.</summary>
    public void RecountIfClosed()
    {
        if (!RecountWaits || GameRunning || _analysing > 0 || Rescan is null) return;
        RecountWaits = HistoryRead = false; // the scan says anew
        Rescan();
    }

    /// <summary>The scan is over; only one that was <paramref name="completed"/> lets a goal's baseline or verdict be decided.</summary>
    public void EndScan(bool completed)
    {
        if (completed) HistoryRead = true;
        Scan = null;
        if (completed && GoalRunning) Refresh();
    }

    /// <summary>Longer than any read takes (the parser is stopped after a minute): one that still hangs no longer holds the verdict up.</summary>
    static readonly TimeSpan ReadLimit = TimeSpan.FromMinutes(3);

    /// <summary>Every game there is has been read, so what is decided now is decided from all of them.</summary>
    bool AllRead => HistoryRead && (_analysing == 0 || Clock() - _lastRead >= ReadLimit);

    /// <summary>Counts the games since the last look and, at the 15th, decides the verdict for good. First in <see cref="Refresh"/>: his line follows it.</summary>
    void AdvanceGoal()
    {
        SavedGoal.ReadAgain();
        if (Goal is not { Result: null } goal) return;
        var history = History.Games(goal.Mode);
        var old = goal.Counting < RocketLeagueMetrics.CurrentCounting;
        var recounted = AllRead && !RecountWaits;
        if (old && recounted && Goals.Recount(goal, history, History.Holds) is { } again) { SavedGoal.Save(goal = again); old = false; }
        if (goal.BaselineOpen && recounted && !old) SavedGoal.Save(goal = Goals.CloseBaseline(goal, history));
        var games = Goals.Played(goal, history, History.Holds);
        // Until everything is read, these may not be the first 15. Still counted the old way by then: it ends without a comparison,
        // unless the saved games could not be read this run, for the next start may do better.
        if (games.Count == Goals.Length && (old || goal.BaselineOpen ? recounted : AllRead) && !(old && History.Unread))
        {
            goal = goal with { Mixed = old };
            SavedGoal.Save(goal with { Games = games, Result = Goals.Judge(goal, games) });
            GoalEnding = false;
        }
        else if (!games.SequenceEqual(goal.Games)) SavedGoal.Save(goal with { Games = games });
    }

    /// <summary>The offer, the bar and the words, once <see cref="Focus"/> is known.</summary>
    void RefreshGoal()
    {
        // Both lists are replaced only when something changed: the app refreshes every minute, and new rows would drop the
        // keyboard focus and fade the newest segment in again.
        if (Goal is { } goal)
        {
            var s = Goals.Stat(goal.Stat);
            IReadOnlyList<GoalStep> steps = [.. Enumerable.Range(0, Goals.Length).Select(i => i < goal.Games.Count
                ? new GoalStep(true, i == goal.Games.Count - 1,
                    $"Game {i + 1}: {(Goals.Value(s, [goal.Games[i]]) is { } v ? Goals.Format(s, v) : "no shots")}, {(goal.Games[i].Result == "W" ? "win" : "loss")}")
                : new GoalStep(false, false, ""))];
            if (!steps.SequenceEqual(GoalSteps)) GoalSteps = steps;
            if (goal is { Result: not null, Verdict: null } && _goalWording != goal.Start) _ = WordVerdict(goal);
        }
        else
        {
            _goalOptions = Goals.Options(History.Games(Mode), Focus?.Key);
            var pick = PickedGoal?.Stat.Key;
            GoalChoice[] choices = [.. _goalOptions.Select((o, i) => new GoalChoice(o, o.Stat.Key == pick, i == 0, Settings.CoachFirst))];
            if (!choices.Select(c => (c.Key, c.Now, c.Picked, c.Tag)).SequenceEqual(GoalChoices.Select(c => (c.Key, c.Now, c.Picked, c.Tag)))) GoalChoices = choices;
        }
        NotifyGoal();
    }

    /// <summary>
    /// The model words the verdict once. No key, an error or no answer in time leaves the local line, so there is always one.
    /// Closing the app before the words are in leaves none stored, and the next start comes here again.
    /// </summary>
    async Task WordVerdict(Goal goal)
    {
        _goalWording = goal.Start;
        string? words = null;
        if (!NeedsKey && AskGoal is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TakeTimeout);
                words = await AskGoal(goal, timeout.Token).WaitAsync(timeout.Token);
            }
            catch (Exception) { /* the local line stands in */ }
        }
        // Gone meanwhile (another player was picked): these words belong to nothing.
        if (Goal is { Result: not null } now && now.Start == goal.Start) SavedGoal.Save(now with { Verdict = string.IsNullOrWhiteSpace(words) ? Goals.LocalVerdict(now) : words });
        if (_goalWording == goal.Start) _goalWording = null;
        NotifyGoal();
    }

    /// <summary>The one behaviour stat to work on while a goal runs, whatever the mode; null without a running goal.</summary>
    public string? GoalFix => Goal is { Result: null } g ? Goals.Stat(g.Stat).FixKey : null;

    /// <summary>The stat takes are about: a running goal's and no other (none in 1v1 for double commits), else the biggest gap.</summary>
    WinLossStat? FocusOf(DashboardStats stats) => GoalFix is { } key ? stats.WinsVsLosses.FirstOrDefault(s => s.Key == key) : stats.BiggestGap;

    /// <summary>How his usual line ends while there is a goal.</summary>
    string? GoalSays => Goal switch
    {
        null => null,
        { Result: not null } => "your goal's done. The verdict's right below.",
        { Games.Count: Goals.Length } => $"your goal's {Goals.Length} games are in. The verdict comes next.",
        { Games.Count: 0 } => "your goal starts with the next one.",
        { Games.Count: var n } => $"you're {n} {(n == 1 ? "game" : "games")} into your goal. Back to it.",
    };

    // ---- Words ----

    GoalOption? PickedGoal => _goalOptions.FirstOrDefault(o => o.Stat.Key == _goalPick) ?? _goalOptions.FirstOrDefault();

    /// <summary>The goal's stat with its value before and over the goal's games.</summary>
    (GoalStat Stat, double Before, double? Now)? GoalNow => Goal is { } g && Goals.Stat(g.Stat) is var s
        ? (s, Goals.Value(s, g.Baseline) ?? 0, Goals.Value(s, g.Games)) : null;
    int GoalPlayed => Goal?.Games.Count ?? 0;

    public string GoalTitle => GoalNow is var (s, _, _)
        ? $"Goal: {char.ToLowerInvariant(s.Aim[0])}{s.Aim[1..]}{(ShowModePills ? $" · {ReplaySet.ModeName(Goal!.Mode)}" : "")}" : "";
    public string GoalAsk => PickedGoal is { } o ? $"{o.Stat.Aim} over your next {Goals.Length} saved games?" : "";
    public string GoalCount => $"{GoalPlayed} of {Goals.Length} games";
    public string GoalSoFar => GoalNow is not var (s, before, now) ? ""
        : Goal!.Counting < RocketLeagueMetrics.CurrentCounting ? $"{Goals.Format(s, before)}{(s.Percent ? "" : " a game")} before." // new games are counted another way
        : GoalPlayed < Goals.FirstLook || now is not { } sofar
            ? $"{Goals.Format(s, before)}{(s.Percent ? "" : " a game")} before. Too early to compare."
            : $"{Goals.Format(s, sofar)}{(s.Percent ? "" : " a game")} so far, {Goals.Format(s, before)} before.";
    public string GoalAdvice => GoalNow is var (s, _, _) ? CoachLine.Fix(s.FixKey) : "";
    public string GoalNumbers => GoalNow is var (s, before, now)
        ? $"{s.Label}: {Goals.Format(s, before)}{(s.Percent ? "" : " a game")} before, {(now is { } n ? Goals.Format(s, n) : "no shots")} now." : "";
    public string GoalMark => Goal?.Result switch { GoalResult.Improved => "↑ Improved", GoalResult.Worse => "↓ Worse", GoalResult.NoChange => "≈ No change", _ => "" };
    public bool GoalImproved => Goal?.Result == GoalResult.Improved;
    public string GoalVerdict => Goal?.Verdict ?? "";
    public string GoalPendingLine => $"{Settings.CoachFirst} is going over your {Goals.Length} games…";
    public string GoalEndAsk => GoalPlayed == 0 ? "End this goal? No game counted yet." : $"End this goal at {GoalPlayed} of {Goals.Length}? There's no verdict then.";

    // ---- Which parts show ----

    /// <summary>The goal has the Next game strip's place, so the dashboard names one fix at a time.</summary>
    public bool ShowGoal => GoalStage != GoalStage.Hidden;
    public bool GoalOffered => GoalStage == GoalStage.Offer;
    public bool GoalDeclined => GoalStage == GoalStage.Declined;
    public bool GoalRunning => GoalStage == GoalStage.Running;
    public bool GoalDone => GoalStage == GoalStage.Verdict;
    /// <summary>The verdict and its numbers are up, the coach is still finding the words.</summary>
    public bool GoalPending => GoalDone && Goal?.Verdict is null;
    public bool GoalBarMoves => GoalPending && !GameRunning;
    public bool GoalWorded => GoalDone && !GoalPending;
    public bool GoalRuns => GoalRunning && !GoalEnding;
    public bool GoalEnds => GoalRunning && GoalEnding;
    public bool GoalShowsBar => GoalRunning || GoalDone;
    public bool GoalAdvises => GoalRuns && ShowsFix;
    /// <summary>The Next game sentence stays on top of the offer.</summary>
    public bool GoalKeepsFix => (GoalOffered || GoalDeclined) && ShowsFix && !string.IsNullOrEmpty(NextGame);
    public bool GoalOwnTag => GoalOffered && !GoalKeepsFix;

    // ---- What the player does ----

    [RelayCommand]
    void PickGoal(string key)
    {
        _goalPick = key;
        foreach (var c in GoalChoices) c.Picked = c.Key == key;
        NotifyGoal();
    }

    [RelayCommand]
    void StartGoal()
    {
        if (Goal is not null || SavedGoal.Unread || PickedGoal is not { } o) return;
        SavedGoal.Save(new Goal(o.Stat.Key, Mode, Clock(), o.Baseline) { BaselineOpen = !AllRead || RecountWaits, Counting = RocketLeagueMetrics.CurrentCounting });
        NewOffer();
        Refresh();
    }

    [RelayCommand] void ChooseGoal() => GoalChoosing = true;
    [RelayCommand] void DeclineGoal() { _goalDeclined = true; GoalChoosing = false; NotifyGoal(); }
    [RelayCommand] void OfferGoal() { _goalDeclined = false; NotifyGoal(); }
    [RelayCommand] void AskEndGoal() => GoalEnding = true;
    [RelayCommand] void KeepGoal() => GoalEnding = false;
    /// <summary>Ends a running goal without a verdict, or puts a finished one away; either way the next offer comes up.</summary>
    [RelayCommand] void ClearGoal() { SavedGoal.Save(null); NewOffer(); Refresh(); }

    /// <summary>The next offer starts clean, whatever was picked, declined or open before.</summary>
    void NewOffer() { _goalPick = null; _goalDeclined = GoalChoosing = GoalEnding = false; }

    void NotifyGoal()
    {
        foreach (var n in (string[])[nameof(GoalStage), nameof(ShowGoal), nameof(GoalChoices), nameof(GoalSteps), nameof(GoalPending), nameof(GoalBarMoves), nameof(GoalTitle), nameof(GoalAsk),
                     nameof(GoalCount), nameof(GoalSoFar), nameof(GoalAdvice), nameof(GoalNumbers), nameof(GoalMark), nameof(GoalImproved), nameof(GoalVerdict),
                     nameof(GoalPendingLine), nameof(GoalEndAsk), nameof(GoalOffered), nameof(GoalDeclined), nameof(GoalRunning), nameof(GoalDone), nameof(GoalWorded),
                     nameof(GoalRuns), nameof(GoalEnds), nameof(GoalShowsBar)])
            OnPropertyChanged(n);
        NotifyReminder(); // its offer waits while the goal asks
        NotifyHero();
    }
}
