using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

/// <summary>The replay folder's Browse and its warning, and the links out: what's new, report a problem.</summary>
public partial class SettingsViewModel
{
    public const string ReleasesUrl = "https://github.com/KifoPL/couch-debrief/releases";
    public const string IssuesUrl = "https://github.com/KifoPL/couch-debrief/issues/new/choose";

    /// <summary>Opens a folder picker and returns the chosen path, or null. The window wires it; tests set their own.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    /// <summary>Tests replace it: whether a folder exists.</summary>
    public Func<string, bool> FolderExists { get; init { field = value; MarkYou(); } } = Directory.Exists;

    partial void OnReplayFolderChanged(string value) { OnPropertyChanged(nameof(FolderWarning)); ClearError(SettingsSection.You); MarkYou(); }

    /// <summary>A typed folder that isn't there. The default one may not exist before the first saved replay, so it never warns.</summary>
    public string? FolderWarning => ReplayFolder is { } f && !string.IsNullOrWhiteSpace(f)
                                    && !string.Equals(f.Trim(), RocketLeague.RocketLeague.DefaultReplayFolder, StringComparison.OrdinalIgnoreCase)
                                    && !FolderExists(f.Trim())
        ? "This folder doesn't exist. Replays saved by the game won't show up."
        : null;

    [RelayCommand]
    async Task BrowseReplayFolder()
    {
        if (PickFolder is null) return;
        if (await PickFolder() is { Length: > 0 } picked) ReplayFolder = picked;
    }

    [RelayCommand] void OpenWhatsNew() => OpenUrl(ReleasesUrl);
    [RelayCommand] void ReportProblem() => OpenUrl(IssuesUrl);
}
