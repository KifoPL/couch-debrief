namespace CouchDebrief.Core;

/// <summary>The six coaches, in the order Settings shows them. Each has a fixed look, voice and pronouns; only the first name can change.</summary>
public enum CoachId { John, Marzipan, Jason, Vanessa, Yuki, Tm8 }

/// <summary>What the player goes by, so the coach's words fit. Not set until the player says so.</summary>
public enum PlayerPronouns { NotSet, He, She, They }

/// <summary>How the UI and the prompt refer to the coach: "she'll have notes", "her take", "(she/her)".</summary>
public sealed record Pronouns(string Will, string Possessive, string Label);

/// <summary>One coach: the default first name, the pronouns and what the tile in Settings says.</summary>
public sealed record CoachInfo(string Name, Pronouns Pronouns, string Says);

public static class Coaches
{
    static readonly Pronouns He = new("he'll", "his", "he/him"), She = new("she'll", "her", "she/her"), They = new("they'll", "their", "they/them");

    public static CoachInfo Of(CoachId coach) => coach switch
    {
        CoachId.Marzipan => new("Marzipan", They, "Soft and kind"),
        CoachId.Jason => new("Jason", He, "Calm and quiet"),
        CoachId.Vanessa => new("Vanessa", She, "Sassy and a diva"),
        CoachId.Yuki => new("Yuki", She, "Acts like she doesn't care"),
        CoachId.Tm8 => new("Tm8", He, "Your average teammate"),
        _ => new("John", He, "Honest and funny"),
    };

    /// <summary>A name the player never typed: empty or a coach's own. Picking another coach replaces it.</summary>
    public static bool IsDefaultName(string? name) =>
        string.IsNullOrWhiteSpace(name) || Enum.GetValues<CoachId>().Any(c => Of(c).Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
}
