using CommunityToolkit.Mvvm.ComponentModel;

namespace CouchDebrief.App.ViewModels;

/// <summary>The sections of Settings, in the order of the list.</summary>
public enum SettingsSection { You, RocketLeague, Coach, Ai, Appearance, App }

/// <summary>One row of the list. The mark says that something in the section waits for the player.</summary>
public sealed partial class SettingsTab(string title) : ObservableObject
{
    public string Title { get; } = title;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool Waits { get; set; }
    /// <summary>The mark in words, so it never rests on a dot alone.</summary>
    public string AccessibleName => Waits ? $"{Title}, needs a look" : Title;
}

/// <summary>Which section is open, which ones wait for the player, and where a failed Save goes.</summary>
public partial class SettingsViewModel
{
    public SettingsTab YouTab { get; } = new("You and replays");
    public SettingsTab RocketLeagueTab { get; } = new("Rocket League");
    public SettingsTab CoachTab { get; } = new("Your coach");
    public SettingsTab AiTab { get; } = new("AI connection");
    public SettingsTab AppearanceTab { get; } = new("Appearance");
    public SettingsTab AppTab { get; } = new("App");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionIndex))]
    public partial SettingsSection Section { get; set; }

    /// <summary>For the list, which says -1 while it is being built or taken down.</summary>
    public int SectionIndex { get => (int)Section; set { if (Enum.IsDefined((SettingsSection)value)) Section = (SettingsSection)value; } }

    /// <summary>Where the error in the bottom bar is put right; null when it belongs to no section.</summary>
    SettingsSection? _errorSection;

    /// <summary>A Save that could not go through opened the section with the cause; the window moves the focus there.</summary>
    public event Action? SaveBlocked;

    void Blocked(SettingsSection? section)
    {
        _errorSection = section;
        if (section is { } s) Section = s;
        MarkSections();
        SaveBlocked?.Invoke();
    }

    partial void OnErrorChanged(string? value)
    {
        if (value is null) _errorSection = null;
        MarkSections();
    }

    /// <summary>Something in a section changed: an error put right there goes, one from another section stays.</summary>
    void ClearError(SettingsSection changed)
    {
        if (_errorSection is null || _errorSection == changed) Error = null;
    }

    partial void OnLookupChanged(PlayerLookup value) => MarkYou();

    /// <summary>On its own, since it looks at the disk.</summary>
    void MarkYou() => YouTab.Waits = Lookup == PlayerLookup.Unsure || FolderWarning is not null;

    void MarkSections()
    {
        RocketLeagueTab.Waits = _errorSection == SettingsSection.RocketLeague || ReminderIsProblem;
        AiTab.Waits = _errorSection == SettingsSection.Ai;
    }
}
