using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>Where finding the player stands: still reading replays, found someone, no clear answer, or no replays yet.</summary>
public enum PlayerLookup { Looking, Found, Unsure, NoReplays }

/// <summary>One player from the recent replays in the "That's not me" list.</summary>
public sealed partial class PlayerChoice(PlayerIdentity.Candidate candidate) : ObservableObject
{
    public PlayerIdentity.Candidate Candidate { get; } = candidate;
    public string Id => Candidate.Id;
    public string Name => Candidate.Name;
    public string Seen => Candidate.Of == 0 ? "" : Candidate.Games == Candidate.Of ? $"in all {Candidate.Of} recent replays" : $"in {Candidate.Games} of {Candidate.Of} recent replays";
    /// <summary>"Epic · in 14 of 15 recent replays": enough to tell yourself from your duo partner.</summary>
    public string Line => string.Join(" · ", new[] { Candidate.Platform, Seen }.Where(s => s.Length > 0));

    /// <summary>The one detection found; the list tags it so going back to automatic is just picking it again.</summary>
    [ObservableProperty] public partial bool IsDetected { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public partial class SettingsViewModel
{
    public ObservableCollection<PlayerChoice> Players { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLooking), nameof(IsNoReplays), nameof(ShowPlayerRow))]
    public partial PlayerLookup Lookup { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlayerRow), nameof(PlayerName), nameof(PlayerLine))]
    public partial PlayerChoice? Player { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayerLine))]
    public partial bool PickedByHand { get; private set; }

    /// <summary>The "Which one is you?" list is showing, in place of the player row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlayerRow))]
    public partial bool PickerOpen { get; private set; }

    bool _chosen; // the user picked in this window; otherwise Save keeps whatever the app has now

    public bool IsLooking => Lookup == PlayerLookup.Looking;
    public bool IsNoReplays => Lookup == PlayerLookup.NoReplays;
    public bool ShowPlayerRow => Player is not null && Lookup == PlayerLookup.Found && !PickerOpen;
    /// <summary>Settings from before PlayerName, for someone not in the recent replays: no name to show, but still the saved player.</summary>
    public string PlayerName => Player is null ? "" : Player.Name.Length > 0 ? Player.Name : "Your saved player";
    public string PlayerLine => Player is null ? "" : string.Join(" · ", new[]
    {
        PickedByHand ? "Picked by you" : "",
        Player.Line.Length > 0 || !_loaded ? Player.Line : "Not in your recent replays",
    }.Where(s => s.Length > 0));

    bool _loaded; // the players from the replays are in

    string Coach => string.IsNullOrWhiteSpace(CoachFirstName) ? "John" : CoachFirstName.Trim();
    public string LookingLine => $"{Coach} is looking for you in your replays…";
    public string NoReplaysLine => $"Save a replay in Rocket League and {Coach} finds you in it.";

    partial void OnCoachFirstNameChanged(string value) { OnPropertyChanged(nameof(LookingLine)); OnPropertyChanged(nameof(NoReplaysLine)); }

    void InitPlayer(Settings s)
    {
        if (s.PlayerId is { } id)
        {
            // Platform and counts come with the replays (SetPlayers); until then, the saved name.
            Player = new PlayerChoice(new(id, s.PlayerName ?? "", "", 0, 0)) { IsSelected = true, IsDetected = !s.PlayerPicked };
            PickedByHand = s.PlayerPicked;
            // No name yet (settings from before PlayerName): "looking" until the replays name them.
            Lookup = Player.Name.Length > 0 ? PlayerLookup.Found : PlayerLookup.Looking;
        }
        else Lookup = PlayerLookup.Looking;
    }

    /// <summary>
    /// The players in the recent replays and, when known, who detection found. Called when Settings opens and again
    /// when detection lands while it is open. A pick (saved earlier or made in this window) is never overridden.
    /// </summary>
    public void SetPlayers(IReadOnlyList<PlayerIdentity.Candidate> candidates, string? detectedId, bool stillLooking = false)
    {
        var keep = Player;
        Players.Clear();
        foreach (var c in candidates) Players.Add(new PlayerChoice(c) { IsDetected = c.Id == detectedId });
        NotMeCommand.NotifyCanExecuteChanged();

        var current = PickedByHand || _chosen ? keep?.Id : detectedId ?? keep?.Id;
        _loaded = true;
        Player = Players.FirstOrDefault(p => p.Id == current) ?? (current == keep?.Id ? keep : null);
        foreach (var p in Players) p.IsSelected = p == Player;
        Lookup = Player is not null ? PlayerLookup.Found
            : stillLooking ? PlayerLookup.Looking
            : candidates.Count == 0 ? PlayerLookup.NoReplays
            : PlayerLookup.Unsure;
        // No clear answer: the list is the question, so it opens by itself. A list the user opened ("That's not me") stays open.
        PickerOpen = Lookup == PlayerLookup.Unsure || (PickerOpen && keep is not null && Player is not null);
        OnPropertyChanged(nameof(PlayerLine)); // the same saved player may now be "not in your recent replays"
    }

    /// <summary>The list needs the players from the replays; until they are read there is nothing to pick from.</summary>
    bool CanPick => Players.Count > 0;

    [RelayCommand(CanExecute = nameof(CanPick))]
    void NotMe() => PickerOpen = true;

    /// <summary>Closes the list without a change (Esc). With nobody chosen yet the list is the question, so it stays.</summary>
    [RelayCommand]
    void ClosePicker() { if (Player is not null) PickerOpen = false; }

    [RelayCommand]
    void Choose(PlayerChoice choice)
    {
        _chosen = true;
        Player = choice;
        PickedByHand = !choice.IsDetected;
        foreach (var p in Players) p.IsSelected = p == choice;
        Lookup = PlayerLookup.Found;
        PickerOpen = false;
    }

    /// <summary>What Save writes: the pick made here, or else the player the app has right now (detection may have saved one since this window opened).</summary>
    (string? Id, string? Name, bool Picked) PlayerToSave(Settings now) =>
        _chosen && Player is { } p ? (p.Id, p.Name, PickedByHand) : (now.PlayerId, now.PlayerName, now.PlayerPicked);
}
