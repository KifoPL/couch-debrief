using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

public enum RuntimeStage { Missing, Downloading, Verifying, Installing, Ready, Failed }

/// <summary>Why a download ended without a runtime; each has its own line.</summary>
public enum RuntimeProblem { Other, Offline, Stalled, DiskFull, Mismatch, Vanished }

public sealed class RuntimeDownloadException(RuntimeProblem problem) : Exception(problem.ToString())
{
    public RuntimeProblem Problem { get; } = problem;
}

/// <summary>
/// GitHub's Copilot runtime on this PC: not here, on its way, or ready. One per app, shared by Settings and the dashboard, so
/// closing Settings doesn't stop a download. The disk and the network are delegates the app wires to <see cref="CopilotInstaller"/>.
/// </summary>
public partial class CopilotRuntime : ObservableObject
{
    static readonly CopilotPackage Package = CopilotPackage.Pinned;
    const double Mb = 1024 * 1024; // as Windows shows sizes
    public static string Size => $"{Package.ArchiveBytes / Mb:0} MB";
    public static string InstalledSize => $"{Package.UnpackedBytes / Mb:0} MB";
    /// <summary>Rounded up to 10 MB.</summary>
    public static string SpaceNeeded => $"{Math.Ceiling(Package.SpaceNeeded / (10 * Mb)) * 10:0} MB";

    /// <summary>Downloads, verifies and installs, reporting the stage and the percent on the UI thread. Throws <see cref="RuntimeDownloadException"/>.</summary>
    public Func<Action<RuntimeStage, int>, CancellationToken, Task> Fetch { get; init; } = (_, _) => Task.CompletedTask;
    /// <summary>Deletes the files; false when they are in use and go at the next start.</summary>
    public Func<bool> Delete { get; init; } = () => true;
    /// <summary>Takes back a <see cref="Delete"/> that returned false; false when the files are gone after all.</summary>
    public Func<bool> Restore { get; init; } = () => true;
    /// <summary>Whether the files are on disk right now: another copy of the app may have removed them.</summary>
    public Func<bool> IsOnDisk { get; init; } = () => true;
    /// <summary>The drive the files go to, such as "C:".</summary>
    public string Drive { get; init; } = "C:";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(IsBusy), nameof(CanCancel), nameof(CanDownload), nameof(Line), nameof(Error), nameof(HasError), nameof(DownloadLabel))]
    public partial RuntimeStage Stage { get; set; } = RuntimeStage.Ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line))]
    public partial int Percent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error))]
    public partial RuntimeProblem Problem { get; set; }

    /// <summary>The player cancelled or removed it: nothing fetches it by itself again until they press Download. Saved in the settings.</summary>
    [ObservableProperty] public partial bool Declined { get; set; }

    /// <summary>Removed while in use: the files go at the next start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadLabel))]
    public partial bool RemovedInUse { get; set; }

    public bool IsReady => Stage == RuntimeStage.Ready;
    public bool IsBusy => Stage is RuntimeStage.Downloading or RuntimeStage.Verifying or RuntimeStage.Installing;
    public bool CanCancel => Stage is RuntimeStage.Downloading or RuntimeStage.Verifying;
    public bool CanDownload => Stage is RuntimeStage.Missing or RuntimeStage.Failed;

    public string Line => Stage switch
    {
        RuntimeStage.Downloading => $"Downloading… {Percent}%",
        RuntimeStage.Verifying => "Verifying…",
        RuntimeStage.Installing => "Installing…",
        _ => "",
    };
    /// <summary>"Copilot isn't downloaded" or, removed but still on disk, "Copilot is removed".</summary>
    public string Absent => RemovedInUse ? "Copilot is removed" : "Copilot isn't downloaded";
    public string InstalledLine => $"Installed v{Package.Version}";
    public string DownloadLabel => Stage == RuntimeStage.Failed ? "Try again" : RemovedInUse ? "Use Copilot again" : $"Download · {Size}";
    public bool HasError => Stage == RuntimeStage.Failed;
    public string? Error => Stage != RuntimeStage.Failed ? null : Problem switch
    {
        RuntimeProblem.Offline => "Download failed: couldn't reach GitHub. Check your connection.",
        RuntimeProblem.Stalled => "Download failed: nothing arrived for 30 seconds.",
        RuntimeProblem.DiskFull => $"Copilot needs {SpaceNeeded} free on {Drive} to install.",
        RuntimeProblem.Vanished => "Something deleted Copilot's files right after they were installed. Check your antivirus.",
        RuntimeProblem.Mismatch => "Download failed: the file didn't pass its check, so it was deleted.",
        _ => "Download failed. Nothing was installed.",
    };

    CancellationTokenSource? _run;

    /// <summary>Starts the download unless it is ready or on its way. Never throws.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task Start()
    {
        if (IsReady || IsBusy) return;
        // The stage comes first: every other change is heard by code that may call this again.
        if (RemovedInUse && Restore()) // the files are still here
        {
            Stage = RuntimeStage.Ready;
            RemovedInUse = Declined = false;
            return;
        }
        var run = _run = new CancellationTokenSource();
        Stage = RuntimeStage.Downloading;
        Percent = 0;
        RemovedInUse = Declined = false;
        RuntimeProblem? problem = null;
        try { await Fetch((stage, percent) => { if (_run == run) { Percent = percent; Stage = stage; } }, run.Token); }
        catch (Exception e) { problem = (e as RuntimeDownloadException)?.Problem ?? RuntimeProblem.Other; }
        if (_run != run) return; // Cancel already set the stage
        _run = null; // a report still on its way changes nothing
        Problem = problem ?? default;
        Stage = problem is null ? RuntimeStage.Ready : RuntimeStage.Failed;
    }

    [RelayCommand]
    public void Cancel()
    {
        if (!CanCancel) return; // unpacking finishes; it takes seconds
        var run = _run;
        _run = null;
        run?.Cancel();
        Declined = true;
        Stage = RuntimeStage.Missing;
    }

    public void Remove()
    {
        if (!IsReady) return;
        Declined = true;
        RemovedInUse = !Delete();
        Stage = RuntimeStage.Missing;
    }

    bool _vanished; // the files were gone at the last check; the download since then is the one retry

    public bool KeepsVanishing => Stage == RuntimeStage.Failed && Problem == RuntimeProblem.Vanished;

    /// <summary>Before a take: another copy of the app, the player or an antivirus may have deleted the files meanwhile. Gone once, they count as
    /// not downloaded; gone again after the next download, that is a failure, or it would download 112 MB for ever.</summary>
    public void CheckStillThere()
    {
        if (!IsReady) return;
        if (IsOnDisk()) { _vanished = false; return; }
        if (_vanished) Problem = RuntimeProblem.Vanished;
        Stage = _vanished ? RuntimeStage.Failed : RuntimeStage.Missing;
        _vanished = true;
    }
}
