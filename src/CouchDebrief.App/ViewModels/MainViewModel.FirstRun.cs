using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

/// <summary>What a first run needs: the one-time "start with Windows?" question, and the startup scan's progress.</summary>
public partial class MainViewModel
{
    /// <summary>Saves the answered settings and writes or removes the Run key. The app wires it; tests leave it null.</summary>
    public Action<bool>? ApplyStartup { get; init; }

    /// <summary>The first run asks once whether to start with Windows, instead of switching it on unasked.</summary>
    public bool AskStartup => !Settings.StartupAsked;

    [RelayCommand]
    void AnswerStartup(bool yes)
    {
        Settings = Settings with { StartWithWindows = yes, StartupAsked = true };
        ApplyStartup?.Invoke(yes);
        OnPropertyChanged(nameof(AskStartup));
    }

    /// <summary>The startup scan of older replays: how many it has read of how many. Null when it is not running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Scanning), nameof(ScanLine))]
    public partial (int Done, int Total)? Scan { get; set; }

    /// <summary>Old replays are being read and none has landed yet: the empty card says so instead of "Nothing to roast yet".</summary>
    public bool Scanning => Scan is not null;
    public string ScanLine => Scan is var (done, total) ? $"{done} of {total} read. Your numbers fill in as they land." : "";
}
