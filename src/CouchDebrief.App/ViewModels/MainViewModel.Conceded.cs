using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

public partial class ReplayEntry
{
    /// <summary>The goals against in this game, oldest first; opened from the card or from the take in the conversation.</summary>
    public IReadOnlyList<ConcededRow> ConcededRows { get; private set; } = [];
    [ObservableProperty] public partial bool ConcededOpen { get; set; }

    partial void OnGameChanged(RocketLeagueMetrics? value) =>
        ConcededRows = value is null ? [] : [.. ConcededNotes.Moments(value).Select(m => new ConcededRow(ConcededNotes.Time(m), ConcededNotes.Line(m, value.TeamSize), m.StartFrame))];

    int Against => Game is null ? 0 : Math.Max(ConcededNotes.Count(Game), ConcededRows.Count);
    public bool HasConceded => ConcededRows.Count > 0;
    public string ConcededLabel => Against == 1 ? "1 goal against" : $"{Against} goals against";
    public string ConcededLink => ConcededLabel is "1 goal against" ? "See the goal against" : $"See the {ConcededLabel}";
    /// <summary>In place of the list: no goals against, or a replay with nothing on them.</summary>
    public string ConcededNote => Game is null || HasConceded ? ""
        : Against == 0 ? "No goals against." : $"{ConcededLabel}, but this replay doesn't say where you were.";
    public bool HasConcededNote => ConcededNote.Length > 0;
    /// <summary>The score has more goals than the list: a game read by an older version, or a goal without a team in the replay.</summary>
    public string ConcededMissing => !HasConceded ? "" : (Against - ConcededRows.Count) switch
    {
        0 => "",
        1 => "No data on the other goal.",
        var n => $"No data on the other {n} goals.",
    };
    public bool HasConcededMissing => ConcededMissing.Length > 0;
}

/// <summary>The goals against in each game of the session, one by one (issue #99).</summary>
public partial class MainViewModel
{
    /// <summary>A game's list was asked for from the conversation: the window scrolls its card into sight. Raised before the dashboard opens.</summary>
    public event Action<ReplayEntry>? ConcededShown;

    /// <summary>Opens the dashboard at this game's goals against; without a game, at the newest one's.</summary>
    [RelayCommand]
    void SeeConceded(ReplayEntry? entry)
    {
        if ((entry ?? Latest) is not { HasConceded: true } l) return;
        l.ConcededOpen = true;
        ConcededShown?.Invoke(l);
        if (!SideBySide) DashboardOpen = true; // side by side it is in sight already, and the view to go back to stays the player's
    }
}
