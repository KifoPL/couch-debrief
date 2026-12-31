using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    readonly Settings _original;
    /// <summary>The app's settings right now. Detection can save a player while this window is open; Save builds on those, not on the copy it opened with.</summary>
    readonly Func<Settings>? _current;

    public SettingsViewModel(Settings settings, Func<Settings>? current = null)
    {
        _original = settings;
        _current = current;
        InitPlayer(settings);
        Variant = settings.CoachVariant;
        CoachFirstName = settings.CoachFirstName ?? "";
        StartWithWindows = settings.StartWithWindows;
        ReplayFolder = settings.ReplayFolderOverride ?? RocketLeague.RocketLeague.DefaultReplayFolder;
        AiBaseUrl = settings.AiBaseUrl;
        AiModel = settings.AiModel;
        HasStoredKey = !string.IsNullOrEmpty(settings.AiKeyProtected);
        Tone = settings.CoachTone;
        InitProvider(settings);
        InitCopilot(settings);
        InitChatGpt(settings);
        SaveReminder = _reminderWas = settings.SaveReminder;
        ReminderSound = settings.ReminderSound;
        ReminderVolume = settings.ReminderVolume;
        ShowMe = ShowMeWas = settings.ShowMe;
    }

    /// <summary>How hard the coach goes on you. Save keeps it; the next game's take uses it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGentle), nameof(IsHonest), nameof(IsSavage))]
    public partial CoachTone Tone { get; set; }

    public bool IsGentle { get => Tone == CoachTone.Gentle; set { if (value) Tone = CoachTone.Gentle; } }
    public bool IsHonest { get => Tone == CoachTone.Honest; set { if (value) Tone = CoachTone.Honest; } }
    public bool IsSavage { get => Tone == CoachTone.Savage; set { if (value) Tone = CoachTone.Savage; } }

    /// <summary>What each tone is like. An attitude, not a line he says: the AI words every take fresh from the game.</summary>
    public static string Attitude(CoachTone tone) => tone switch
    {
        CoachTone.Gentle => "Cheers you on, finds what went right, makes the fix sound easy.",
        CoachTone.Savage => "Roasts every mistake like a rival on the couch. Still never swears.",
        _ => "Says what went wrong, plainly. Dry, a little teasing.",
    };
    public string GentleAttitude => Attitude(CoachTone.Gentle);
    public string HonestAttitude => Attitude(CoachTone.Honest);
    public string SavageAttitude => Attitude(CoachTone.Savage);

    public event Action<Settings>? Saved;
    public event Action? Cancelled;

    /// <summary>The app's version and update state for the Version section, and where the save reminder stands; null hides the section
    /// (Settings built alone, as in tests).</summary>
    public MainViewModel? Updates
    {
        get;
        init { field = value; value?.PropertyChanged += OnAppChanged; MarkSections(); }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoachPreview), nameof(HeName), nameof(SheName), nameof(TheyName), nameof(ReminderStatus))]
    public partial string CoachFirstName { get; set; }

    [ObservableProperty] public partial bool StartWithWindows { get; set; }
    [ObservableProperty] public partial string ReplayFolder { get; set; }
    [ObservableProperty] public partial string AiBaseUrl { get; set; }
    partial void OnAiBaseUrlChanged(string value) => ClearError(SettingsSection.Ai);
    [ObservableProperty] public partial string AiModel { get; set; }

    /// <summary>Typed key; empty means "keep the stored one".</summary>
    [ObservableProperty] public partial string NewApiKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyHint))]
    public partial bool HasStoredKey { get; set; }

    [ObservableProperty] public partial string? Error { get; set; }

    public string CoachPreview => $"{CoachFirst} Debrief";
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
        if (BlockSave()) { Blocked(SettingsSection.Ai); return; }
        // Plain http only to this PC (Ollama, LM Studio): anywhere else the key would cross the network readable.
        Uri? url = null;
        if (ShowKeyFields && !(Uri.TryCreate(AiBaseUrl.Trim(), UriKind.Absolute, out url) && (url.Scheme == "https" || url.Scheme == "http" && url.IsLoopback)))
        {
            Error = "The AI endpoint needs to be a full URL, like https://openrouter.ai/api/v1.";
            Blocked(SettingsSection.Ai);
            return;
        }
        var folder = ReplayFolder.Trim();
        var now = _current?.Invoke() ?? _original;
        var (playerId, playerName, picked) = PlayerToSave(now);
        var copilot = CopilotToSave(now);
        var gpt = ChatGptToSave(now);
        var wanted = now with
        {
            SaveReminder = SaveReminder,
            ReminderSound = ReminderSound,
            ReminderVolume = Volume,
            ShowMe = now.ShowMe && (ShowMe || !ShowMeWas), // a yes on the dashboard while this window is open stays
            SaveReminderAsked = now.SaveReminderAsked || ReminderChanged,
            PlayerId = playerId,
            PlayerName = playerName,
            PlayerPicked = picked,
            DetectedPlayerId = now.Detected, // a pick keeps who detection found, for going back to automatic
            CoachFirstName = CoachFirstName.Trim(),
            StartWithWindows = StartWithWindows,
            StartupAsked = true, // the toggle was right there: saving Settings answers the question
            ReplayFolderOverride = folder == RocketLeague.RocketLeague.DefaultReplayFolder ? null : folder,
            // Endpoint, model and key belong together. With a plan picked their fields are hidden and may hold another provider's: all three stay as saved.
            AiBaseUrl = url?.ToString().TrimEnd('/') ?? now.AiBaseUrl,
            AiModel = url is null ? now.AiModel : AiModel.Trim(),
            CoachTone = Tone,
            CoachVariant = Variant,
            AiKeyProtected = url is not null && NewApiKey.Length > 0 ? ApiKeyProtector.Protect(NewApiKey)
                : HasStoredKey ? _original.AiKeyProtected : null,
            UseCopilot = copilot.Use,
            CopilotTokenProtected = copilot.Token,
            CopilotLogin = copilot.Login,
            UseChatGpt = gpt.Use,
            ChatGptTokenProtected = gpt.Token,
            ChatGptEmail = gpt.Email,
            ChatGptPlanUsage = gpt.PlanUsage,
        };
        if (Updates?.TrySave(ref wanted) is { } result and not StatsApiSetupResult.Ok)
        {
            Error = MainViewModel.Explain(result);
            // Only a change of the game's file for these two switches has a place to put it right.
            Blocked(result != StatsApiSetupResult.NotSaved && (ReminderChanged || ShowMe != ShowMeWas) ? SettingsSection.RocketLeague : null);
            return;
        }
        Saved?.Invoke(wanted);
    }
}
