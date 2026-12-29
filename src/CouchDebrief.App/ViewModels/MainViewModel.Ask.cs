using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>One question and the coach's answer to it.</summary>
public sealed partial class AskTurn(string question) : ObservableObject
{
    public string Question => question;
    [ObservableProperty] public partial string Answer { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Pending), nameof(Answered), nameof(Problem), nameof(Downloads))] public partial TakeState State { get; set; }
    /// <summary>The pending or error line.</summary>
    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAction), nameof(Downloads))] public partial string Action { get; set; } = "";
    /// <summary>The bar loops only while Rocket League is closed.</summary>
    [ObservableProperty] public partial bool Moves { get; set; }
    /// <summary>The answer fades in only while Rocket League is closed.</summary>
    [ObservableProperty] public partial bool Fades { get; set; }
    public bool Pending => State == TakeState.Pending;
    public bool Answered => State == TakeState.Ready;
    public bool Problem => !Pending && !Answered;
    public bool HasAction => Action.Length > 0;
    /// <summary>A ChatGPT plan at its limit also offers the player's own API key.</summary>
    [ObservableProperty] public partial bool KeyAction { get; set; }
    /// <summary>Copilot's files are on their way: the line changes with every percent, so a screen reader stays quiet.</summary>
    public bool Downloads => State == TakeState.NoRuntime && !HasAction;
}

/// <summary>Asking the coach about your games (issue #109). The talk lives in memory only.</summary>
public partial class MainViewModel
{
    public const int MaxQuestion = 300;

    /// <summary>Asks the coach a question with the exchanges before it; throws like <see cref="AskCoach"/>.</summary>
    public Func<string, IReadOnlyList<(string Question, string Answer)>, CancellationToken, Task<string>>? AskQuestion { get; set; }

    public ObservableCollection<AskTurn> Turns { get; } = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendQuestionCommand))] public partial string Question { get; set; } = "";
    /// <summary>His bubble holds the last exchange instead of his take.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AskNeedsSetup), nameof(AskShows))] public partial bool TalkOpen { get; private set; }
    public AskTurn? Turn => Turns.LastOrDefault();
    bool Thinking => Turn is { Pending: true };

    bool AnyGames => ModeOptions.Count > 0;
    /// <summary>There is something to ask about, and someone to ask.</summary>
    public bool CanAsk => AnyGames && !NeedsKey && !RuntimeBlocks;
    /// <summary>No AI yet: one line with the way to it, unless his bubble already comes with one.</summary>
    public bool AskNeedsSetup => AnyGames && NeedsKey && (TalkOpen ? Turn?.Action : HeroAction) != Action(TakeState.NoKey);
    public string AskSetupLine => $"Set up the coach and you can ask {Settings.CoachFirst} about your games.";
    public bool AskShows => CanAsk || AskNeedsSetup;
    public string AskHint => Turns.Any(t => t.Answered) ? "Ask a follow-up" : $"Ask {Settings.CoachFirst} about your games";
    public string BackLabel => HeroSession ? "Back to the session" : HeroTakes ? "Back to the take" : "Done";
    /// <summary>No blinking caret behind a running game.</summary>
    public TimeSpan CaretBlink => GameRunning ? TimeSpan.Zero : TimeSpan.FromMilliseconds(500);

    void NotifyAsk()
    {
        foreach (var n in (string[])[nameof(Turn), nameof(CanAsk), nameof(AskNeedsSetup), nameof(AskShows), nameof(AskHint), nameof(BackLabel), nameof(CaretBlink), nameof(AskSetupLine)])
            OnPropertyChanged(n);
        SendQuestionCommand.NotifyCanExecuteChanged();
    }

    string Asked => CoachPrompt.OnlyCharacters(Question ?? "").Trim();
    bool CanSend => CanAsk && !Thinking && Asked.Length > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    void SendQuestion()
    {
        if (!CanSend) return; // Execute does not check it
        var turn = new AskTurn(Asked);
        Question = "";
        if (Turn is { Problem: true } failed) Turns.Remove(failed); // a question that got no answer makes room for the next
        Turns.Add(turn);
        TalkOpen = true;
        _ = AskTurnAsync(turn);
    }

    [RelayCommand] void LeaveTalk() => TalkOpen = false;

    void ClearTalk()
    {
        Turns.Clear();
        TalkOpen = false;
        NotifyHero();
    }

    [RelayCommand]
    void RunAskAction()
    {
        if (Turn is not { Problem: true } t) return;
        if (t.State is TakeState.NoKey or TakeState.BadKey) ShowSettings();
        else if (t.State == TakeState.NoRuntime) _ = Runtime.Start();
        else if (t.State == TakeState.UsedUp) OpenUrl(SettingsViewModel.GptUsageUrl);
        else _ = AskTurnAsync(t);
    }

    /// <summary>The AI was set up anew: a question that failed on the old setup can go out again, when the player says so.</summary>
    void OfferQuestionAgain()
    {
        ShowAskRuntime();
        if (!NeedsKey && Turn is { State: TakeState.NoKey or TakeState.BadKey or TakeState.UsedUp } t) SetTurn(t, TakeState.Failed);
    }

    async Task AskTurnAsync(AskTurn turn)
    {
        SetTurn(turn, TakeState.Pending);
        var setup = AiSetup(Settings);
        try
        {
            using var timeout = new CancellationTokenSource(TakeTimeout);
            turn.Answer = await AskQuestion!(turn.Question, [.. Turns.Where(t => t.Answered).Select(t => (t.Question, t.Answer))], timeout.Token);
            SetTurn(turn, TakeState.Ready);
        }
        catch (CoachTakeException e) when (e.Kind == TakeState.NoRuntime)
        {
            FetchRuntimeIfNeeded(); // Copilot was removed since: on its way back, unless the player declined it
            SetTurn(turn, RuntimeBlocks ? TakeState.NoRuntime : TakeState.Failed);
        }
        catch (CoachTakeException e) { SetTurn(turn, e.Kind); }
        catch (OperationCanceledException) { SetTurn(turn, TakeState.Timeout); }
        catch (Exception) { SetTurn(turn, TakeState.Failed); } // the error's own text may hold anything: never shown
        if (Turns.Contains(turn)) // not cleared meanwhile
        {
            if (!AiSetup(Settings).Equals(setup)) OfferQuestionAgain(); // the old setup was refused, and a new one is saved
            TalkOpen = true; // also when the player went back to the take: the answer was paid for
        }
    }

    /// <summary>A question that found no Copilot files says what his takes say, and follows the download.</summary>
    void ShowAskRuntime()
    {
        if (Turn is { State: TakeState.NoRuntime } t) SetTurn(t, RuntimeBlocks ? TakeState.NoRuntime : TakeState.Failed);
    }

    void SetTurn(AskTurn turn, TakeState state)
    {
        turn.Moves = state == TakeState.Pending && !GameRunning;
        turn.Fades = state == TakeState.Ready && !GameRunning;
        turn.Note = state switch
        {
            TakeState.Pending => $"{Settings.CoachFirst} is going over your games…",
            TakeState.NoKey when PlanUsageOff => $"Turn on plan usage in Settings and you can ask {Settings.CoachFirst} about your games.",
            TakeState.NoKey => AskSetupLine,
            TakeState.BadKey => BadKeyNote,
            TakeState.UsedUp => UsedUpNote,
            TakeState.Timeout => $"No answer from the AI in {TakeTimeout.TotalSeconds:0} seconds.",
            TakeState.RateLimited => "The AI says too many requests.",
            TakeState.NoRuntime => RuntimeNote,
            TakeState.Ready => "",
            _ => "Couldn't reach the AI.",
        };
        turn.Action = state is TakeState.Pending or TakeState.Ready ? "" : state == TakeState.NoRuntime ? RuntimeAction : Action(state);
        turn.KeyAction = state == TakeState.UsedUp && Settings.UseChatGpt;
        turn.State = state;
        NotifyHero();
    }

    /// <summary>What he may use for an answer: the games of the mode on the dashboard.</summary>
    public AskFacts Facts()
    {
        var games = History.Games(Mode);
        var now = Clock();
        return new(games, [.. Replays.Where(r => !r.Duplicate).Select(r => r.Game).OfType<RocketLeagueMetrics>().Where(g => (g.TeamSize ?? 2) == Mode)],
            Dashboard.Build(games, PlaySessions, DashboardPeriod.Week, now), Dashboard.Previous(games, PlaySessions, DashboardPeriod.Week, now),
            Dashboard.Build(games, PlaySessions, DashboardPeriod.Month, now), Mode, now, Focus, GoalFix,
            g => Replays.FirstOrDefault(r => ReferenceEquals(r.Game, g)) is { HasTake: true } r ? r.Take : null);
    }
}
