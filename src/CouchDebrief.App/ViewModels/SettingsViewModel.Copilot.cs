using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

/// <summary>Where the GitHub sign-in is. Failed is anything GitHub refuses that the player can't fix (our app's setup).</summary>
public enum CopilotState { SignedOut, Starting, Waiting, Checking, SignedIn, NoPlan, Expired, Denied, Offline, Failed }

/// <summary>What GitHub's device flow hands out: the code the player types at <paramref name="VerificationUri"/>, and what polling needs.</summary>
public sealed record DeviceCode(string UserCode, string VerificationUri, TimeSpan ExpiresIn, string Device = "", TimeSpan Interval = default);

/// <summary>The account that signed in, and its Copilot plan when known (null: the line says "your Copilot plan").</summary>
public sealed record CopilotAccount(string Login, string? Plan = null);

/// <summary>A sign-in that ended without an account: the code expired, the player denied it, or the account has no Copilot plan.</summary>
public sealed class CopilotSignInException(CopilotState state, string? login = null) : Exception(state.ToString())
{
    public CopilotState State { get; } = state;
    public string? Login { get; } = login;
}

/// <summary>
/// "GitHub Copilot" as one more way to reach an AI. Sign in runs GitHub's device flow (the player types a code at
/// github.com/login/device), then the Copilot SDK checks the account can use Copilot. The network steps are delegates the app wires.
/// </summary>
public partial class SettingsViewModel
{
    /// <summary>Asks GitHub for a device code. Throws <see cref="HttpRequestException"/> offline.</summary>
    public Func<CancellationToken, Task<DeviceCode>> RequestCode { get; set; } = _ => throw new HttpRequestException("not wired");
    /// <summary>Polls until the player approves; returns the token, or throws <see cref="CopilotSignInException"/> (Expired, Denied, Failed).</summary>
    public Func<DeviceCode, CancellationToken, Task<CopilotToken>> AwaitApproval { get; set; } = (_, _) => throw new HttpRequestException("not wired");
    /// <summary>Hands the token to the Copilot SDK: who it is and whether it can use Copilot; throws <see cref="CopilotSignInException"/> (NoPlan).</summary>
    public Func<CopilotToken, CancellationToken, Task<CopilotAccount>> CheckPlan { get; set; } = (_, _) => throw new HttpRequestException("not wired");
    /// <summary>Puts the code on the clipboard. The window wires it.</summary>
    public Action<string> CopyText { get; set; } = _ => { };

    CopilotToken? _copilotToken; // from this window's sign-in, not saved yet
    bool _slowStart; // the code request took long enough to say so

    /// <summary>"Getting a code…" shows only after this, so a fast reply doesn't flicker the button.</summary>
    public TimeSpan PendingLabelDelay { get; init; } = TimeSpan.FromMilliseconds(180);
    CancellationTokenSource? _signIn;
    string? _turnedDown; // the account GitHub just said has no plan; never the saved one
    bool _signedOut; // Sign out pressed and not undone; a sign-in started since doesn't change that until it succeeds

    void InitCopilot(Settings settings)
    {
        if (settings.CopilotTokenProtected is not null && settings.CopilotLogin is { } login)
        {
            CopilotLogin = login;
            State = CopilotState.SignedIn;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(IsBusy), nameof(IsSignedIn), nameof(ShowSignIn), nameof(SignInLabel),
        nameof(CopilotError), nameof(HasCopilotError), nameof(IsNoPlan), nameof(CopilotHint), nameof(ShowCopilotHint), nameof(BusyLine))]
    public partial CopilotState State { get; set; }

    [ObservableProperty] public partial string UserCode { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceHost))]
    public partial string VerificationUri { get; set; } = "https://github.com/login/device";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopilotError), nameof(SignOutLine))]
    public partial string? CopilotLogin { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignedInLine))]
    public partial string? CopilotPlan { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyLabel))]
    public partial bool CodeCopied { get; set; }

    /// <summary>Sign out was pressed: the token is dropped on Save, kept on Cancel or Undo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignOutLine), nameof(HasPendingSignOut), nameof(CopilotHint), nameof(ShowCopilotHint))]
    public partial bool PendingSignOut { get; set; }

    partial void OnPendingSignOutChanged(bool value) => ClearError(SettingsSection.Ai);
    partial void OnStateChanged(CopilotState value) { ClearError(SettingsSection.Ai); ConfirmingRemove = false; RaiseRuntime(); }

    public bool IsCopilotProvider { get => Provider is { IsCopilot: true }; set { if (value) Provider = AiProvider.Copilot; } }
    public bool ShowKeyFields => Provider is { IsPlan: false };

    public bool IsWaiting => State == CopilotState.Waiting;
    public bool IsBusy => State is CopilotState.Waiting or CopilotState.Checking;
    public bool IsSignedIn => State == CopilotState.SignedIn;
    public bool IsNoPlan => State == CopilotState.NoPlan;
    public bool ShowSignIn => State is not (CopilotState.Waiting or CopilotState.Checking or CopilotState.SignedIn);
    public bool HasPendingSignOut => PendingSignOut;

    public string SignInLabel => State switch
    {
        CopilotState.Starting when _slowStart => "Getting a code…",
        CopilotState.Expired => "Get a new code",
        CopilotState.Offline or CopilotState.NoPlan or CopilotState.Failed => "Try again",
        _ => "Sign in with GitHub",
    };

    public string CopyLabel => CodeCopied ? "Copied" : "Copy code";
    public string DeviceHost => VerificationUri.Replace("https://", "");
    public string BusyLine => State == CopilotState.Checking ? "Checking your Copilot plan…" : "Waiting for you to approve it on GitHub…";

    public string SignedInLine => Runtime.IsBusy || Runtime.HasError ? "Copilot is a separate download now. You stay signed in."
        : !Runtime.IsReady ? $"{Runtime.Absent}, so there are no takes."
        : CopilotPlan is { } plan ? $"{plan}. Takes count against your plan." : "Takes count against your Copilot plan.";

    public string? CopilotError => State switch
    {
        CopilotState.NoPlan => $"{_turnedDown ?? "This account"} has no Copilot plan on GitHub.",
        CopilotState.Expired => "The code expired before it was entered.",
        CopilotState.Denied => "Sign-in was cancelled on GitHub.",
        CopilotState.Offline => "Couldn't reach GitHub. Check your connection.",
        CopilotState.Failed => "GitHub didn't accept the sign-in.",
        _ => null,
    };
    public bool HasCopilotError => CopilotError is not null;

    /// <summary>The quiet line next to the sign-in button before anything went wrong.</summary>
    public string? CopilotHint => State == CopilotState.SignedOut && !PendingSignOut ? "No key to paste." : null;
    public bool ShowCopilotHint => CopilotHint is not null;

    public string SignOutLine => $"{CopilotLogin} is signed out when you save.";

    [RelayCommand]
    async Task SignIn()
    {
        Runtime.CheckStillThere(); // the plan check needs it; without it the download shows again
        if (!Runtime.IsReady) return;
        _signIn?.Cancel();
        var cts = _signIn = new CancellationTokenSource();
        Provider = AiProvider.Copilot;
        PendingSignOut = false;
        CodeCopied = false;
        _slowStart = false;
        State = CopilotState.Starting;
        _ = SayGettingCode(cts);
        try
        {
            var code = await RequestCode(cts.Token);
            UserCode = code.UserCode;
            VerificationUri = code.VerificationUri;
            State = CopilotState.Waiting;
            var token = await AwaitApproval(code, cts.Token);
            State = CopilotState.Checking;
            var account = await CheckPlan(token, cts.Token);
            _copilotToken = token;
            _signedOut = false;
            CopilotLogin = account.Login;
            CopilotPlan = account.Plan;
            State = CopilotState.SignedIn;
        }
        catch (OperationCanceledException) { } // Cancel already set the state
        // A sign-in cancelled or restarted meanwhile ends quietly: its late answer must not change (or crash) anything.
        catch (Exception e) when (_signIn == cts)
        {
            _turnedDown = (e as CopilotSignInException)?.Login;
            Runtime.CheckStillThere();
            State = e switch
            {
                CopilotSignInException s => s.State,
                HttpRequestException => CopilotState.Offline,
                CoachTakeException { Kind: TakeState.NoRuntime } => CopilotState.SignedOut, // removed meanwhile: the download shows again
                _ => CopilotState.Failed, // the SDK or its runtime failed in a way we don't know
            };
        }
        catch (Exception) { }
    }

    async Task SayGettingCode(CancellationTokenSource cts)
    {
        await Task.Delay(PendingLabelDelay);
        if (_signIn != cts || State != CopilotState.Starting) return;
        _slowStart = true;
        OnPropertyChanged(nameof(SignInLabel));
    }

    [RelayCommand]
    void CancelSignIn()
    {
        StopSignIn();
        PendingSignOut = _signedOut;
        State = (_copilotToken is not null || _original.CopilotTokenProtected is not null) && CopilotLogin is not null && !_signedOut
            ? CopilotState.SignedIn : CopilotState.SignedOut;
    }

    /// <summary>Drops a sign-in still running, so closing the window stops polling GitHub and closes ChatGPT's callback listener.
    /// Leaves the window's state alone.</summary>
    public void StopSignIn()
    {
        _signIn?.Cancel();
        _signIn = null;
        StopGptSignIn();
    }

    [RelayCommand]
    void CopyCode()
    {
        CopyText(UserCode);
        CodeCopied = true;
    }

    [RelayCommand] void OpenDevicePage() => OpenUrl(VerificationUri);
    [RelayCommand] void OpenCopilotPlans() => OpenUrl("https://github.com/settings/copilot");

    [RelayCommand]
    void SignOut()
    {
        PendingSignOut = _signedOut = true;
        State = CopilotState.SignedOut;
    }

    [RelayCommand]
    void UndoSignOut()
    {
        PendingSignOut = _signedOut = false;
        State = CopilotState.SignedIn;
    }

    /// <summary>Save with Copilot picked needs a signed-in account.</summary>
    bool BlockCopilotSave()
    {
        if (State == CopilotState.SignedIn) return false;
        if (ShowGate)
        {
            Error = Runtime.IsBusy ? "Wait for the download, then sign in with GitHub." : "Download Copilot and sign in first, or pick another provider.";
            return true;
        }
        Error = IsBusy || State == CopilotState.Starting ? "Finish signing in on GitHub first." : "Sign in with GitHub first, or pick an API key provider.";
        return true;
    }

    /// <summary>What Save writes for Copilot: the token encrypted like the API key, the login, and whether Copilot is the pick.
    /// Without a new sign-in it keeps the app's current token: a take may have refreshed it (and retired the old pair) while this was open.
    /// Only Sign out drops it; a sign-in that failed or was cancelled leaves the saved account as it was.</summary>
    (bool Use, string? Token, string? Login) CopilotToSave(Settings now)
    {
        if (_signedOut) return (false, null, null);
        if (State != CopilotState.SignedIn) return (false, now.CopilotTokenProtected, now.CopilotLogin);
        return (Provider is { IsCopilot: true }, _copilotToken is not null ? ApiKeyProtector.Protect(_copilotToken.ToJson()) : now.CopilotTokenProtected, CopilotLogin);
    }
}
