using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>What a goal's "Show me" says. <c>Asking</c>: before the app changes the game's file. <c>NotChanged</c>: it could not.</summary>
public enum ShowMeState { Ready, Opening, Opened, OpenedAtStart, OpenedBehind, NotSetUp, Asking, NotChanged, NeedsRestart, GameClosed, Failed, FileGone }

/// <summary>One goal against: when it went in, the coach's line on it, and "Show me" when the replay's start frame is known.</summary>
public partial class ConcededRow(string time, string line, int? startFrame = null) : ObservableObject
{
    public string Time { get; } = time;
    public string Line { get; } = line;
    public int? StartFrame { get; } = startFrame;
    public bool CanShow => StartFrame is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLabel), nameof(ShowName), nameof(ShowNote), nameof(HasShowNote), nameof(Opening), nameof(ShowAnswer),
        nameof(HasShowAnswer), nameof(Asking))]
    public partial ShowMeState Show { get; set; }
    /// <summary>For <see cref="ShowMeState.NotChanged"/>: what went wrong.</summary>
    internal string Problem = "";

    public bool Opening => Show == ShowMeState.Opening;
    public bool Asking => Show == ShowMeState.Asking;
    public string ShowLabel => Show switch { ShowMeState.Opening => "Opening", ShowMeState.Failed => "Try again", _ => "Show me" };
    /// <summary>For a screen reader: starts with what the link says, and names the goal.</summary>
    public string ShowName => Show switch
    {
        ShowMeState.Opening => $"Opening the goal at {Time} in Rocket League",
        ShowMeState.Failed => $"Try again: show the goal at {Time} in Rocket League",
        _ => $"Show the goal at {Time} in Rocket League",
    };
    public string ShowNote => Show switch
    {
        ShowMeState.Opened => "It's on in Rocket League.",
        ShowMeState.OpenedAtStart => $"It's on in Rocket League, from the start. This goal is at {Time}.",
        ShowMeState.OpenedBehind => "It's open in Rocket League. Switch to the game to watch.",
        ShowMeState.NotSetUp => "Rocket League needs one setting turned on first.",
        ShowMeState.Asking => "This changes one of Rocket League's settings files and keeps the rest of it.",
        ShowMeState.NotChanged => Problem,
        ShowMeState.NeedsRestart => "Restart Rocket League once, then this works.",
        ShowMeState.GameClosed => "Start Rocket League first.",
        ShowMeState.Failed => "Rocket League didn't open the replay.",
        ShowMeState.FileGone => "This replay is no longer in your replay folder.",
        _ => "",
    };
    public bool HasShowNote => ShowNote.Length > 0;
    /// <summary>The next step of the setup.</summary>
    public string ShowAnswer => Show switch
    {
        ShowMeState.NotSetUp => "Set it up",
        ShowMeState.Asking => "Turn it on",
        ShowMeState.NotChanged => "Try again",
        _ => "",
    };
    public bool HasShowAnswer => ShowAnswer.Length > 0;
}

public partial class ReplayEntry
{
    public bool CanShowGoals => ConcededRows.Any(r => r.CanShow);
}

/// <summary>"Show me": opens a goal against in Rocket League, a few seconds before it went in (issue #99).</summary>
public partial class MainViewModel
{
    /// <summary>Opens this replay file in the game at this frame; the last one is the match in it, when known. The app wires it.</summary>
    public Func<string, int, string?, Task<OpenedReplay>> OpenReplay { get; init; } = (_, _, _) => Task.FromResult(OpenedReplay.Failed);

    /// <summary>Connected to the game, and a match may be on: nothing is opened then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMeWaits))]
    public partial bool InMatch { get; set; }
    /// <summary><see cref="InMatch"/> only because the app connected too late to know.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMeWaitsNote))]
    public partial bool CannotTellMatch { get; set; }
    public string ShowMeWaitsNote => CannotTellMatch
        ? "Couch Debrief can't tell yet if you're in a match. Show me works after your next match ends."
        : "You're in a match. Show me works again when it ends.";
    partial void OnInMatchChanged(bool value) => FollowShowMe();

    ConcededRow? _shown; // the one goal with something to say
    bool Opening => _shown is { Opening: true };
    /// <summary>Every "Show me" is off until the match ends. Not while a replay opens: that starts as a match too.</summary>
    public bool ShowMeWaits => InMatch && !Opening;

    /// <summary>The link that is opening stays on, so it keeps the keyboard focus; pressing it again does nothing.</summary>
    bool CanShowConceded(ConcededRow? row) => row is not null && (Opening ? row == _shown : !InMatch);

    [RelayCommand(CanExecute = nameof(CanShowConceded), AllowConcurrentExecutions = true)]
    async Task ShowConceded(ConcededRow? row)
    {
        if (Opening || !CanShowConceded(row) || row!.StartFrame is not { } frame) return;
        var entry = Replays.FirstOrDefault(r => r.ConcededRows.Contains(row));
        var path = entry?.Path;
        if (!File.Exists(path)) Say(row, ShowMeState.FileGone);
        else if (!StatsApiSetup.NeededBy(Settings)) Say(row, ShowMeState.NotSetUp);
        else if (Blocked is { } why) Say(row, why);
        else if (StatsApi != StatsApiStage.Connected) Say(row, ShowMeState.Failed);
        else
        {
            Say(row, ShowMeState.Opening);
            var opened = OpenedReplay.Failed;
            try { opened = await OpenReplay(path, frame, entry!.Game?.MatchGuid); }
            finally
            {
                Say(row, opened switch
                {
                    OpenedReplay.Opened => ShowMeState.Opened,
                    OpenedReplay.AtStart => ShowMeState.OpenedAtStart,
                    OpenedReplay.Behind => ShowMeState.OpenedBehind,
                    OpenedReplay.InMatch => ShowMeState.Ready, // the line under the list says why
                    _ => ShowMeState.Failed,
                });
            }
        }
    }

    ShowMeState? Blocked => StatsApi switch
    {
        StatsApiStage.GameClosed => ShowMeState.GameClosed,
        StatsApiStage.NeedsRestart or StatsApiStage.NoAnswer => ShowMeState.NeedsRestart,
        _ => null,
    };

    /// <summary>"Set it up" only asks; the answer to that changes the game's file, the same way as for the save reminder.</summary>
    [RelayCommand]
    void AnswerShowMe(ConcededRow row)
    {
        if (row.Show == ShowMeState.NotSetUp) { Say(row, ShowMeState.Asking); return; }
        if (row.Show is not (ShowMeState.Asking or ShowMeState.NotChanged)) return;
        (var result, Settings) = ApplySettings(Settings with { ShowMe = true });
        row.Problem = Explain(result) ?? "";
        Say(row, result == StatsApiSetupResult.Ok ? Blocked ?? ShowMeState.Ready : ShowMeState.NotChanged);
    }

    [RelayCommand]
    void LeaveShowMe(ConcededRow row) => Say(row, ShowMeState.Ready);

    void Say(ConcededRow row, ShowMeState state)
    {
        if (_shown != row) _shown?.Show = ShowMeState.Ready;
        _shown = row;
        row.Show = state;
        OnPropertyChanged(nameof(ShowMeWaits));
        ShowConcededCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The game started, closed or began a match, or the setting changed: what a goal said before may no longer hold.</summary>
    void FollowShowMe()
    {
        ShowConcededCommand.NotifyCanExecuteChanged();
        if (_shown is not { } row) return;
        if (row.Show switch
        {
            ShowMeState.GameClosed or ShowMeState.NeedsRestart => Blocked ?? ShowMeState.Ready,
            ShowMeState.Opened or ShowMeState.OpenedAtStart or ShowMeState.OpenedBehind when InMatch || StatsApi != StatsApiStage.Connected => ShowMeState.Ready,
            ShowMeState.NotSetUp or ShowMeState.Asking or ShowMeState.NotChanged when StatsApiSetup.NeededBy(Settings) => ShowMeState.Ready,
            _ => row.Show,
        } is var now && now != row.Show) Say(row, now);
    }
}
