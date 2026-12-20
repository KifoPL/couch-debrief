namespace CouchDebrief.Core;

/// <summary>Which coach sits on the couch: the same thumbstick drawn as he (John as drawn), she (eyelashes) or they (freckles).</summary>
public enum CoachVariant { He, She, They }

/// <summary>How the UI and the prompt refer to the coach: "she'll have notes", "her take", "(she/her)".</summary>
public sealed record Pronouns(string Will, string Possessive, string Label);

/// <summary>Each coach's default first name and pronouns: one table, so the names can still change.</summary>
public static class Coaches
{
    public static string DefaultFirst(CoachVariant v) => v switch
    {
        CoachVariant.She => "Jane",
        CoachVariant.They => "Jules",
        _ => "John",
    };

    public static Pronouns PronounsOf(CoachVariant v) => v switch
    {
        CoachVariant.She => new("she'll", "her", "she/her"),
        CoachVariant.They => new("they'll", "their", "they/them"),
        _ => new("he'll", "his", "he/him"),
    };

    /// <summary>A name the user never typed: empty or one of the default names. Switching coach replaces it.</summary>
    public static bool IsDefaultName(string? name) =>
        string.IsNullOrWhiteSpace(name) || Enum.GetValues<CoachVariant>().Any(v => DefaultFirst(v).Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
}
