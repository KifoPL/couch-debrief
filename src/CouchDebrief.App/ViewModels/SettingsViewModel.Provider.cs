using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

/// <summary>AI provider presets: pick one and the endpoint and model fill in, with a link to that provider's key page.</summary>
public partial class SettingsViewModel
{
    /// <summary>The provider the saved key belongs to (from the saved endpoint).</summary>
    AiProvider _savedProvider = AiProvider.Custom;
    /// <summary>What Custom comes back to: the saved custom endpoint and model, else OpenRouter's endpoint and no model.</summary>
    string _customUrl = AiProvider.OpenRouterUrl, _customModel = "";
    bool _init;

    void InitProvider(Settings settings)
    {
        _savedProvider = AiProvider.FromUrl(settings.AiBaseUrl);
        if (_savedProvider.IsCustom) { _customUrl = settings.AiBaseUrl; _customModel = settings.AiModel; }
        // Fresh install (no key, no model): nothing picked yet, so the section opens on the choice. A saved model is kept.
        _init = true;
        Provider = settings.UseChatGpt ? AiProvider.ChatGpt
            : settings.UseCopilot ? AiProvider.Copilot
            : HasStoredKey || !string.IsNullOrWhiteSpace(settings.AiModel) ? _savedProvider : null;
        _init = false;
    }

    [ObservableProperty] public partial AiProvider? Provider { get; set; }

    partial void OnProviderChanged(AiProvider? oldValue, AiProvider? newValue)
    {
        if (!_init && newValue is not null)
        {
            if (oldValue is { IsCustom: true }) { _customUrl = AiBaseUrl; _customModel = AiModel; } // coming back to Custom keeps what was typed
            if (newValue.IsCustom) { AiBaseUrl = _customUrl; AiModel = _customModel; }
            else if (newValue == _savedProvider) { AiBaseUrl = _original.AiBaseUrl; AiModel = _original.AiModel; } // back to the saved one: its own model, not the preset
            else if (!newValue.IsPlan) { AiBaseUrl = newValue.BaseUrl; AiModel = newValue.Model; } // a plan keeps the key setup for coming back
            ClearError(SettingsSection.Ai);
        }
        RaiseProvider();
    }

    partial void OnNewApiKeyChanged(string value) { ClearError(SettingsSection.Ai); RaiseProvider(); }

    partial void OnHasStoredKeyChanged(bool value) { ClearError(SettingsSection.Ai); RaiseProvider(); }

    void RaiseProvider()
    {
        foreach (var name in new[] { nameof(HasProvider), nameof(NoProvider), nameof(IsNamed), nameof(IsCustomProvider), nameof(KeyLink),
                     nameof(KeyWarning), nameof(HasKeyWarning), nameof(ShowKeyHint), nameof(IsOpenAi), nameof(IsAnthropic), nameof(IsGemini), nameof(IsCustom),
                     nameof(IsCopilotProvider), nameof(IsChatGptProvider), nameof(ShowKeyFields) })
            OnPropertyChanged(name);
    }

    public bool HasProvider => Provider is not null;
    public bool NoProvider => Provider is null;
    public bool IsNamed => Provider is { IsCustom: false, IsPlan: false };
    public bool IsCustomProvider => Provider is { IsCustom: true };

    public bool IsOpenAi { get => Provider == AiProvider.OpenAi; set { if (value) Provider = AiProvider.OpenAi; } }
    public bool IsAnthropic { get => Provider == AiProvider.Anthropic; set { if (value) Provider = AiProvider.Anthropic; } }
    public bool IsGemini { get => Provider == AiProvider.Gemini; set { if (value) Provider = AiProvider.Gemini; } }
    public bool IsCustom { get => Provider == AiProvider.Custom; set { if (value) Provider = AiProvider.Custom; } }

    public string KeyLink => Provider?.KeyLink ?? "";

    /// <summary>Why the key won't work with the picked provider, or null. A typed key's prefix is a hint; a saved key from another provider is certain.</summary>
    public string? KeyWarning
    {
        get
        {
            if (Provider is null or { IsPlan: true }) return null;
            var typed = NewApiKey.Trim();
            if (typed.Length > 0)
                return AiProvider.FromKey(typed) is { IsCustom: false } whose && whose != Provider && !Provider.IsCustom
                    ? $"That looks like {Article(whose.Name)} {whose.Name} key, not {Article(Provider.Name)} {Provider.Name} one." : null;
            return HasStoredKey && Provider != _savedProvider
                ? $"Your saved key is for {_savedProvider.Name}. {(Provider.IsCustom ? "Paste the key for this endpoint." : $"Paste {Article(Provider.Name)} {Provider.Name} key.")}"
                : null;
        }
    }
    public bool HasKeyWarning => KeyWarning is not null;
    public bool ShowKeyHint => !HasKeyWarning;

    static string Article(string name) => name is "OpenAI" or "Anthropic" ? "an" : "a";

    /// <summary>Save would keep a key that belongs to another provider: say so instead.</summary>
    bool BlockSave()
    {
        if (Provider is { IsCopilot: true }) return BlockCopilotSave();
        if (Provider is { IsChatGpt: true }) return BlockChatGptSave();
        if (Provider is null || NewApiKey.Trim().Length > 0 || !HasStoredKey || Provider == _savedProvider) return false;
        Error = $"Paste {(Provider.IsCustom ? "the key for this endpoint" : $"{Article(Provider.Name)} {Provider.Name} key")}, or switch back to {_savedProvider.Name}.";
        return true;
    }

    /// <summary>Opens a provider's key page in the browser. Tests replace it.</summary>
    public Action<string> OpenUrl { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    [RelayCommand]
    void OpenKeyPage()
    {
        if (Provider is { KeyPage.Length: > 0 } p) OpenUrl(p.KeyPage);
    }
}
