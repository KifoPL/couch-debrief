using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

/// <summary>Where the update check is. Failed is only shown where the user asked for something (a download); a failed check stays silent.</summary>
public enum UpdateStage { None, Checking, Available, Downloading, Ready, Failed }

/// <summary>The update offer: John says it when he has nothing else to say, Settings shows it in its Version section.</summary>
public partial class MainViewModel
{
    /// <summary>The running version: Velopack's when installed, else the build's (set by CI from the tag).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionLine))]
    public partial string AppVersion { get; set; } = "";

    /// <summary>Finds a newer release on GitHub; null when up to date. Throws when GitHub can't be reached (private repo, offline).
    /// Null when this copy can't update (run from source): then nothing is checked.</summary>
    public Func<CancellationToken, Task<string?>>? CheckUpdate { get; init; }
    /// <summary>Downloads the found release, reporting 0–100.</summary>
    public Func<Action<int>, CancellationToken, Task>? DownloadUpdate { get; init; }
    /// <summary>Velopack's ApplyUpdatesAndRestart: exits, swaps the files, starts the new version.</summary>
    public Action? ApplyUpdate { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateLine), nameof(UpdateAction), nameof(HasUpdateAction), nameof(UpdateBusy), nameof(UpdateChecking), nameof(CanCheckNow))]
    public partial UpdateStage Update { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateLine))]
    public partial string NewVersion { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateLine))]
    public partial int UpdateProgress { get; set; }
    /// <summary>The check itself failed (silent on the dashboard); false when a download the user started failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateLine), nameof(UpdateAction), nameof(HasUpdateAction), nameof(CanCheckNow))]
    public partial bool CheckFailed { get; set; }

    partial void OnUpdateChanged(UpdateStage value) => NotifyHero();
    partial void OnAppVersionChanged(string value) => NotifyHero();
    partial void OnNewVersionChanged(string value) => NotifyHero();
    partial void OnUpdateProgressChanged(int value) { OnPropertyChanged(nameof(HeroNote)); CountInTalk(); }
    partial void OnCheckFailedChanged(bool value) => NotifyHero();

    /// <summary>One line for the state: Settings, and John's note while he offers it.</summary>
    public string UpdateLine => Update switch
    {
        UpdateStage.Checking => "Checking for updates…",
        UpdateStage.Available => $"Version {NewVersion} is out.",
        UpdateStage.Downloading => $"Downloading {NewVersion}… {UpdateProgress}%",
        UpdateStage.Ready => $"Version {NewVersion} is ready.",
        UpdateStage.Failed when CheckFailed => "Couldn't check for updates. Trying again next start.",
        UpdateStage.Failed => $"The download of {NewVersion} stopped.",
        _ => "Up to date.",
    };

    public string UpdateAction => Update switch
    {
        UpdateStage.Available or UpdateStage.Ready => "Update and restart",
        UpdateStage.Failed when !CheckFailed => "Try again",
        _ => "",
    };
    public bool HasUpdateAction => UpdateAction.Length > 0;
    public bool UpdateChecking => Update == UpdateStage.Checking;
    public bool UpdateBusy => Update is UpdateStage.Checking or UpdateStage.Downloading;

    public string VersionLine => $"Couch Debrief {AppVersion}";

    /// <summary>John offers the update while he has nothing newer to say: a take or the session summary always wins, and the offer comes back after.</summary>
    public bool JohnUpdates => !HeroSession && !HeroTakes
                               && (Update is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready || Update == UpdateStage.Failed && !CheckFailed);
    string JohnUpdateLine => Update switch
    {
        UpdateStage.Downloading => "Downloading the update.",
        UpdateStage.Ready => $"Update's ready. Version {NewVersion}.",
        UpdateStage.Failed => "The update didn't download.",
        _ => $"Update's out. Version {NewVersion}.",
    };
    string JohnUpdateFace => Update switch
    {
        UpdateStage.Failed => "shocked",
        UpdateStage.Downloading => "watching",
        _ => "smug",
    };

    /// <summary>On start: asks GitHub once. Any failure (private repo, offline) ends quietly; it tries again next start.</summary>
    public async Task CheckForUpdate(CancellationToken ct = default)
    {
        if (CheckUpdate is null) return;
        CheckFailed = false;
        Update = UpdateStage.Checking;
        try
        {
            var found = await CheckUpdate(ct);
            if (found is null) { Update = UpdateStage.None; return; }
            NewVersion = found;
            Update = UpdateStage.Available;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            CheckFailed = true;
            Update = UpdateStage.Failed;
        }
    }

    async Task Download()
    {
        if (DownloadUpdate is null) return;
        CheckFailed = false;
        UpdateProgress = 0;
        Update = UpdateStage.Downloading;
        try
        {
            await DownloadUpdate(p => UpdateProgress = p, default);
            Update = UpdateStage.Ready;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Update = UpdateStage.Failed;
        }
    }

    /// <summary>"Check for updates" in Settings and the tray: only for a copy that can update, and not while one is under way.</summary>
    public bool CanCheckNow => CheckUpdate is not null && (Update == UpdateStage.None || Update == UpdateStage.Failed && CheckFailed);

    [RelayCommand]
    Task CheckNow() => CanCheckNow ? CheckForUpdate() : Task.CompletedTask;

    /// <summary>The one update action: download and restart in one click, retry a failed download, or restart into a ready one.</summary>
    [RelayCommand]
    async Task RunUpdate()
    {
        if (Update == UpdateStage.Available || Update == UpdateStage.Failed && !CheckFailed) await Download();
        if (Update == UpdateStage.Ready) ApplyUpdate?.Invoke();
    }
}
