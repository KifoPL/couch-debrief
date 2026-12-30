namespace CouchDebrief.App.ViewModels;

/// <summary>A Copilot player whose runtime isn't here (just updated, cancelled, failed): the line under John says so, and the
/// newest game's take waits for it instead of failing.</summary>
public partial class MainViewModel
{
    /// <summary>The one place that decides whether Copilot may download by itself while Rocket League runs. False: it waits until the game closes.
    /// The player's own Download press always starts at once.</summary>
    public bool DownloadsDuringGame { get; init; } = true;

    /// <summary>Writes <see cref="Settings"/> to disk after the player's answer about the download changed. The app wires it.</summary>
    public Action? SaveSettings { get; init; }

    public CopilotRuntime Runtime
    {
        get;
        init
        {
            field = value;
            value.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(CopilotRuntime.Percent): // up to four a second while a game may run: only what shows it
                        OnPropertyChanged(nameof(HeroNote));
                        OnPropertyChanged(nameof(HeroBarValue));
                        ShowAskRuntime();
                        break;
                    case nameof(CopilotRuntime.Stage):
                        if (value.IsReady) AskWaiting();
                        ShowAskRuntime();
                        NotifyHero();
                        break;
                    case nameof(CopilotRuntime.RemovedInUse) or nameof(CopilotRuntime.Problem):
                        ShowAskRuntime();
                        NotifyHero();
                        break;
                    case nameof(CopilotRuntime.Declined):
                        Settings = Settings with { CopilotDownloadDeclined = value.Declined };
                        SaveSettings?.Invoke();
                        break;
                }
            };
        }
    } = new();

    /// <summary>Signed in with Copilot and picked, but nothing to run it with yet.</summary>
    public bool RuntimeBlocks => Settings.UseCopilot && !Settings.UseChatGpt && !NeedsKey && !Runtime.IsReady;

    bool TakeWaits => (HeroSession ? SummaryState : Latest?.TakeState) == TakeState.NoRuntime;
    bool HeroRuntime => RuntimeBlocks && !JohnUpdates && !HeroSpeaks;

    /// <summary>On start, at each saved game and on a switch back to Copilot: fetches the runtime for a signed-in Copilot player, unless they
    /// cancelled or removed it. Files that something keeps deleting are not fetched again before "Try again" or a restart.</summary>
    public void FetchRuntimeIfNeeded()
    {
        if (Settings.UseCopilot) Runtime.CheckStillThere();
        if (RuntimeBlocks && Runtime is { Declined: false, KeepsVanishing: false } && (DownloadsDuringGame || !GameRunning)) _ = Runtime.Start();
    }

    void AskWaiting()
    {
        if (Latest is { TakeState: TakeState.NoRuntime } l) _ = AskTake(l);
        if (SummaryState == TakeState.NoRuntime && !_summaryWaits) _ = AskSummary();
    }

    string RuntimeNote
    {
        get
        {
            var john = Settings.CoachFirst;
            var after = TakeWaits ? $" {john}'s {(HeroSession ? "summary" : "take")} comes right after." : "";
            return Runtime.Stage switch
            {
                RuntimeStage.Downloading => $"Downloading Copilot… {Runtime.Percent}%{(after.Length > 0 ? "." : "")}{after}",
                RuntimeStage.Verifying or RuntimeStage.Installing => $"Installing Copilot…{after}",
                RuntimeStage.Failed => Runtime.Problem switch
                {
                    RuntimeProblem.Offline => "Copilot didn't download: couldn't reach GitHub.",
                    RuntimeProblem.Stalled => "Copilot didn't download: nothing arrived for 30 seconds.",
                    RuntimeProblem.DiskFull or RuntimeProblem.Vanished => Runtime.Error!,
                    RuntimeProblem.Mismatch => "Copilot didn't download: the file didn't pass its check.",
                    _ => "Copilot didn't download.",
                },
                _ => $"{Runtime.Absent}, so {john} has no takes.",
            };
        }
    }

    string RuntimeAction => Runtime.CanDownload ? Runtime.DownloadLabel : "";
    bool HeroDownloads => HeroRuntime || JohnUpdates;
    /// <summary>The bar loops while the AI is asked, and follows the percent of a download. A loop costs a running game frames, so then
    /// there is no bar for a take, only the line above it.</summary>
    public bool HeroBarMoves => !HeroDownloads && !GameRunning;
    public bool HeroBarShows => HeroPending && (HeroDownloads || HeroBarMoves);
    public int HeroBarValue => HeroRuntime ? Runtime.Percent : UpdateProgress;
}
