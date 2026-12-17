using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    readonly Settings _original;

    public SettingsViewModel(Settings settings)
    {
        _original = settings;
        CoachFirstName = settings.CoachFirst;
        StartWithWindows = settings.StartWithWindows;
        ReplayFolder = settings.ReplayFolderOverride ?? RocketLeague.RocketLeague.DefaultReplayFolder;
        AiBaseUrl = settings.AiBaseUrl;
        AiModel = settings.AiModel;
        HasStoredKey = !string.IsNullOrEmpty(settings.AiKeyProtected);
    }

    public event Action<Settings>? Saved;
    public event Action? Cancelled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachPreview))]
    public partial string CoachFirstName { get; set; }

    [ObservableProperty] public partial bool StartWithWindows { get; set; }
    [ObservableProperty] public partial string ReplayFolder { get; set; }
    [ObservableProperty] public partial string AiBaseUrl { get; set; }
    [ObservableProperty] public partial string AiModel { get; set; }

    /// <summary>Typed key; empty means "keep the stored one".</summary>
    [ObservableProperty] public partial string NewApiKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyHint))]
    public partial bool HasStoredKey { get; set; }

    [ObservableProperty] public partial string? Error { get; set; }

    public string CoachPreview => $"{(string.IsNullOrWhiteSpace(CoachFirstName) ? "John" : CoachFirstName.Trim())} Debrief";
    public string KeyHint => HasStoredKey
        ? "A key is saved, encrypted for your Windows account. Type a new one to replace it."
        : "Stored encrypted for your Windows account. Without a key you still get the stats.";

    [RelayCommand]
    void ResetReplayFolder() => ReplayFolder = RocketLeague.RocketLeague.DefaultReplayFolder;

    [RelayCommand]
    void ForgetKey() { NewApiKey = ""; HasStoredKey = false; }

    [RelayCommand]
    void Cancel() => Cancelled?.Invoke();

    [RelayCommand]
    void Save()
    {
        if (!Uri.TryCreate(AiBaseUrl.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http"))
        {
            Error = "The AI endpoint needs to be a full URL, like https://openrouter.ai/api/v1.";
            return;
        }
        var folder = ReplayFolder.Trim();
        Saved?.Invoke(_original with
        {
            CoachFirstName = CoachFirstName.Trim(),
            StartWithWindows = StartWithWindows,
            ReplayFolderOverride = folder == RocketLeague.RocketLeague.DefaultReplayFolder ? null : folder,
            AiBaseUrl = url.ToString().TrimEnd('/'),
            AiModel = AiModel.Trim(),
            AiKeyProtected = NewApiKey.Length > 0 ? ApiKeyProtector.Protect(NewApiKey)
                : HasStoredKey ? _original.AiKeyProtected : null,
        });
    }
}
