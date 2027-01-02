using CommunityToolkit.Mvvm.ComponentModel;

namespace CouchDebrief.App.ViewModels;

/// <summary>What shows when the window has room for both views.</summary>
public partial class MainViewModel
{
    /// <summary>The window has room for both views; the window says so.</summary>
    [ObservableProperty] public partial bool Wide { get; set; }
    partial void OnWideChanged(bool value) => SyncTalk();

    bool WideMode => Wide && !Settings.OneColumn;
    /// <summary>Both views are up. Before the first game there is nothing to put on the right, so the greeting has the window.</summary>
    public bool SideBySide => WideMode && !NoGamesYet;
    /// <summary>Side by side his words are in the conversation next door, so a game's card does not say them again.</summary>
    public bool TakesInCards => !SideBySide;
    public bool TalkShows => WideMode || !DashboardOpen;
    public bool DashboardShows => SideBySide || !WideMode && DashboardOpen;
    /// <summary>With both views up, or nothing to switch to, the header has only Settings.</summary>
    public bool SwitchShows => !WideMode;

    void LayoutChanged()
    {
        foreach (var n in (string[])[nameof(SideBySide), nameof(TakesInCards), nameof(TalkShows), nameof(DashboardShows), nameof(SwitchShows)]) OnPropertyChanged(n);
    }
}
