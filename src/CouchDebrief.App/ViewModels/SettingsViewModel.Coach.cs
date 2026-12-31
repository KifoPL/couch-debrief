using CommunityToolkit.Mvvm.ComponentModel;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

/// <summary>Which coach: John (he/him), Jane (she/her) or Jules (they/them). Save keeps it; the art, default name and pronouns follow.</summary>
public partial class SettingsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHe), nameof(IsShe), nameof(IsThey), nameof(CoachPreview), nameof(NamePlaceholder),
        nameof(HeName), nameof(SheName), nameof(TheyName), nameof(LookingLine), nameof(NoReplaysLine), nameof(ReminderStatus))]
    public partial CoachVariant Variant { get; set; }

    // A name the user never typed follows the pick; a typed name stays.
    partial void OnVariantChanged(CoachVariant value) { if (Coaches.IsDefaultName(CoachFirstName)) CoachFirstName = ""; }

    public bool IsHe { get => Variant == CoachVariant.He; set { if (value) Variant = CoachVariant.He; } }
    public bool IsShe { get => Variant == CoachVariant.She; set { if (value) Variant = CoachVariant.She; } }
    public bool IsThey { get => Variant == CoachVariant.They; set { if (value) Variant = CoachVariant.They; } }

    public string NamePlaceholder => Coaches.DefaultFirst(Variant);

    /// <summary>The first name the coach goes by: the typed one, else the picked coach's default.</summary>
    string CoachFirst => string.IsNullOrWhiteSpace(CoachFirstName) ? Coaches.DefaultFirst(Variant) : CoachFirstName.Trim();

    /// <summary>The name a tile shows: the typed name on the picked coach, the default on the others.</summary>
    string NameOf(CoachVariant v) => v == Variant ? CoachFirst : Coaches.DefaultFirst(v);
    public string HeName => NameOf(CoachVariant.He);
    public string SheName => NameOf(CoachVariant.She);
    public string TheyName => NameOf(CoachVariant.They);
}
