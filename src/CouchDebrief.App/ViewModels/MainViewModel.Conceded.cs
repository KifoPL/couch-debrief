using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>One goal against: when it went in and the coach's line on it.</summary>
public sealed record ConcededRow(string Time, string Line);

public partial class ReplayEntry
{
    /// <summary>The goals against in this game, oldest first; opened from the card or from under John's bubble.</summary>
    public IReadOnlyList<ConcededRow> ConcededRows { get; private set; } = [];
    [ObservableProperty] public partial bool ConcededOpen { get; set; }

    partial void OnGameChanged(RocketLeagueMetrics? value) =>
        ConcededRows = value is null ? [] : [.. ConcededNotes.Moments(value).Select(m => new ConcededRow(ConcededNotes.Time(m), ConcededNotes.Line(m, value.TeamSize)))];

    int Against => Game is null ? 0 : Math.Max(ConcededNotes.Count(Game), ConcededRows.Count);
    public bool HasConceded => ConcededRows.Count > 0;
    public string ConcededLabel => Against == 1 ? "1 goal against" : $"{Against} goals against";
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
    /// <summary>The newest game's list was asked for from the hero: the window scrolls its card into sight.</summary>
    public event Action<ReplayEntry>? ConcededShown;

    public bool HeroHasConceded => !HeroSession && Latest is { HasConceded: true };
    public string HeroConceded => !HeroHasConceded ? "" : Latest!.ConcededLabel is "1 goal against" ? "See the goal against" : $"See the {Latest.ConcededLabel}";

    /// <summary>The row under the bubble has something in it; an empty row would leave a gap.</summary>
    public bool HeroHasLinks => HeroCanShare || HeroHasConceded;

    [RelayCommand]
    void SeeConceded()
    {
        if (Latest is not { HasConceded: true } l) return;
        l.ConcededOpen = true;
        ConcededShown?.Invoke(l);
    }
}
