using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

/// <summary>GitHub Copilot's download in Settings: first the download, then the sign-in takes its place. Remove gives the space back.</summary>
public partial class SettingsViewModel
{
    /// <summary>The app's one runtime. It outlives this window, so <see cref="Closed"/> lets go of it.</summary>
    public CopilotRuntime Runtime
    {
        get;
        init { field = value; value.PropertyChanged += OnRuntimeChanged; }
    } = new();

    void OnRuntimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CopilotRuntime.Percent) or nameof(CopilotRuntime.Line)) return; // the view binds to those itself
        if (e.PropertyName == nameof(CopilotRuntime.Stage)) ClearError(SettingsSection.Ai);
        RaiseRuntime();
    }

    /// <summary>The window is gone: stops a sign-in still running and lets go of the shared runtime and the app. A download goes on.</summary>
    public void Closed()
    {
        StopSignIn();
        Runtime.PropertyChanged -= OnRuntimeChanged;
        Updates?.PropertyChanged -= OnAppChanged;
    }

    void RaiseRuntime()
    {
        foreach (var n in (string[])[nameof(ShowGate), nameof(ShowSignInButton), nameof(ShowRuntimeStart), nameof(ShowRuntimeBusy), nameof(ShowRuntimeHint), nameof(ShowInstalled), nameof(CanRemove),
                     nameof(SignedInLine), nameof(ShowLinks), nameof(ShowSignedInConfirm), nameof(ShowSignedOutConfirm)])
            OnPropertyChanged(n);
    }

    /// <summary>Nothing to sign in to before the download.</summary>
    public bool ShowGate => !Runtime.IsReady && ShowSignIn;
    public bool ShowSignInButton => !ShowGate;
    /// <summary>The Download (or Try again) button, with the reason above it.</summary>
    public bool ShowRuntimeStart => Runtime.CanDownload && (ShowGate || IsSignedIn);
    public bool ShowRuntimeBusy => Runtime.IsBusy && (ShowGate || IsSignedIn);
    public bool ShowRuntimeHint => ShowGate && Runtime is { HasError: false, RemovedInUse: false };

    /// <summary>Signed out with the runtime here: its version and Remove, under the sign-in button.</summary>
    public bool ShowInstalled => Runtime.IsReady && State == CopilotState.SignedOut && !ConfirmingRemove;
    public bool CanRemove => Runtime.IsReady;

    [ObservableProperty] public partial bool ConfirmingRemove { get; set; }
    partial void OnConfirmingRemoveChanged(bool value) => RaiseRuntime();
    bool ShowConfirm => ConfirmingRemove && Runtime.IsReady;
    public bool ShowSignedInConfirm => ShowConfirm && IsSignedIn;
    public bool ShowSignedOutConfirm => ShowConfirm && State == CopilotState.SignedOut;
    public bool ShowLinks => !ShowConfirm;
    public string RemoveLabel => $"Remove {CopilotRuntime.InstalledSize}";

    [RelayCommand] void AskRemove() => ConfirmingRemove = true;
    [RelayCommand] void KeepRuntime() => ConfirmingRemove = false;
    [RelayCommand] void RemoveRuntime() { ConfirmingRemove = false; Runtime.Remove(); }
}
