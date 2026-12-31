using CommunityToolkit.Mvvm.ComponentModel;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

/// <summary>Which of the six coaches, and the player's own pronouns. Save keeps both; the art, default name and voice follow the coach.</summary>
public partial class SettingsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachPreview), nameof(NamePlaceholder), nameof(LookingLine), nameof(NoReplaysLine), nameof(ReminderStatus))]
    public partial CoachId Coach { get; set; }

    partial void OnCoachChanged(CoachId value)
    {
        if (Coaches.IsDefaultName(CoachFirstName)) CoachFirstName = ""; // a name the player never typed follows the pick; a typed name stays
        NameTiles();
    }

    /// <summary>The coaches to pick from. Each tile starts its idle somewhere else, so the six never move as one.</summary>
    public IReadOnlyList<CoachTile> CoachTiles => field ??=
        [.. Enum.GetValues<CoachId>().Zip((double[])[1100, 5200, 2600, 6900, 3800, 300], (c, at) => new CoachTile(this, c, at))];

    void NameTiles()
    {
        foreach (var t in CoachTiles) t.Follow();
    }

    public string NamePlaceholder => Coaches.Of(Coach).Name;

    /// <summary>The first name the coach goes by: the typed one, else the picked coach's default.</summary>
    internal string CoachFirst => string.IsNullOrWhiteSpace(CoachFirstName) ? NamePlaceholder : CoachFirstName.Trim();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSet), nameof(IsHe), nameof(IsShe), nameof(IsThey))]
    public partial PlayerPronouns PlayerPronouns { get; set; }

    public bool IsNotSet { get => PlayerPronouns == PlayerPronouns.NotSet; set { if (value) PlayerPronouns = PlayerPronouns.NotSet; } }
    public bool IsHe { get => PlayerPronouns == PlayerPronouns.He; set { if (value) PlayerPronouns = PlayerPronouns.He; } }
    public bool IsShe { get => PlayerPronouns == PlayerPronouns.She; set { if (value) PlayerPronouns = PlayerPronouns.She; } }
    public bool IsThey { get => PlayerPronouns == PlayerPronouns.They; set { if (value) PlayerPronouns = PlayerPronouns.They; } }
}

/// <summary>One coach to pick in Settings.</summary>
public sealed class CoachTile(SettingsViewModel settings, CoachId coach, double startAt) : ObservableObject
{
    public CoachId Coach => coach;
    public double StartAt => startAt;
    public string Says => Coaches.Of(coach).Says;
    /// <summary>The typed name on the picked coach, the coach's own on the others.</summary>
    public string Name => IsPicked ? settings.CoachFirst : Coaches.Of(coach).Name;
    public bool IsPicked { get => settings.Coach == coach; set { if (value) settings.Coach = coach; } }

    internal void Follow()
    {
        OnPropertyChanged(nameof(IsPicked));
        OnPropertyChanged(nameof(Name));
    }
}
