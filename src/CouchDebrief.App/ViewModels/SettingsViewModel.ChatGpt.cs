using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CouchDebrief.Core;

namespace CouchDebrief.App.ViewModels;

/// <summary>Where Sign in with ChatGPT is. Cancelled: the player said no on ChatGPT's page. Failed: anything OpenAI refused that the
/// player can't fix (a bad callback, a registration without an issued client id, an ID token that doesn't check out). NotEligible:
/// the account's plan can't pay for apps (subscription_sharing_user_not_eligible).</summary>
public enum ChatGptState { SignedOut, Waiting, SignedIn, Cancelled, Failed, Offline, NotEligible }

/// <summary>The account that signed in: its email from the ID token, and the connection to save.</summary>
public sealed record ChatGptAccount(string Email, ChatGptToken Token)
{
    /// <summary>The granted scopes include chatgpt.tokens.use.direct.</summary>
    public bool PlanUsage => Token.PlanUsage;

    /// <summary>Never the tokens (<see cref="ChatGptToken.ToString"/> leaves them out too).</summary>
    public override string ToString() => $"ChatGptAccount {{ Email = {Email}, PlanUsage = {PlanUsage} }}";
}

/// <summary>A sign-in to run: the saved connection it reuses (its issued client id and account), its email as the login hint,
/// whether to ask for every permission again (turning plan usage on), and how to open the browser.</summary>
public sealed record ChatGptSignIn(ChatGptToken? Previous, string? Email, bool Consent, Action<string> OpenBrowser);

/// <summary>A sign-in that ended without an account.</summary>
public sealed class ChatGptSignInException(ChatGptState state, string? email = null) : Exception(state.ToString())
{
    public ChatGptState State { get; } = state;
    public string? Email { get; } = email;
}

/// <summary>
/// "ChatGPT" as a way to reach an AI, next to GitHub Copilot under "Your plan". Sign in opens the browser at auth.openai.com and waits
/// for the loopback callback; the whole round trip is one delegate the app wires (<see cref="ChatGptAuth"/>, then a plan check).
/// </summary>
public partial class SettingsViewModel
{
    /// <summary>Runs the browser sign-in. Throws <see cref="ChatGptSignInException"/>, or <see cref="HttpRequestException"/> offline.</summary>
    public Func<ChatGptSignIn, CancellationToken, Task<ChatGptAccount>> SignInWithChatGpt { get; set; } = (_, _) => throw new HttpRequestException("not wired");

    public const string GptUsageUrl = "https://chatgpt.com/settings/usage";

    CancellationTokenSource? _gptSignIn;
    string? _gptAuthorizeUrl; // where the browser went, for "Open it again"
    ChatGptToken? _gptToken; // this window's sign-in, not saved yet
    bool _gptSignedOut; // Sign out pressed and not undone
    string? _gptTurnedDown; // the account OpenAI just said can't use its plan in apps

    void InitChatGpt(Settings settings)
    {
        if (settings.ChatGptTokenProtected is not null && settings.ChatGptEmail is { } email)
        {
            GptEmail = email;
            GptPlanUsage = settings.ChatGptPlanUsage;
            GptState = ChatGptState.SignedIn;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGptWaiting), nameof(IsGptSignedIn), nameof(ShowGptSignIn), nameof(GptSignInLabel), nameof(GptError),
        nameof(HasGptError), nameof(ShowGptHint), nameof(IsGptPlanOn), nameof(IsGptPlanOff), nameof(IsGptLimited),
        nameof(IsGptNotEligible), nameof(GptStatusLine), nameof(HasGptStatusLine), nameof(ShowGptManage), nameof(ShowGptUseKey))]
    public partial ChatGptState GptState { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GptSignOutLine), nameof(GptError))]
    public partial string? GptEmail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGptPlanOn), nameof(IsGptPlanOff), nameof(IsGptLimited), nameof(GptStatusLine), nameof(HasGptStatusLine),
        nameof(ShowGptManage), nameof(ShowGptUseKey))]
    public partial bool GptPlanUsage { get; set; }

    /// <summary>The last take hit the plan's limit (429 subscription_sharing_usage_limit_exceeded). The app sets it when Settings
    /// opens; the next good take or a new sign-in clears it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGptPlanOn), nameof(IsGptLimited), nameof(GptStatusLine), nameof(HasGptStatusLine), nameof(ShowGptUseKey))]
    public partial bool GptLimitReached { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GptSignOutLine), nameof(HasGptPendingSignOut), nameof(ShowGptHint))]
    public partial bool GptPendingSignOut { get; set; }

    /// <summary>A retry that failed while the saved account stays (say "Turn on plan usage" declined on ChatGPT): the signed-in rows
    /// keep showing, with this failure's line next to them. Any new state clears it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GptError), nameof(HasGptError), nameof(IsGptNotEligible), nameof(ShowGptUseKey))]
    public partial ChatGptState? GptFailure { get; set; }

    partial void OnGptStateChanged(ChatGptState value)
    {
        ClearError(SettingsSection.Ai);
        GptFailure = null;
    }
    partial void OnGptPendingSignOutChanged(bool value) => ClearError(SettingsSection.Ai);

    public bool IsChatGptProvider { get => Provider is { IsChatGpt: true }; set { if (value) Provider = AiProvider.ChatGpt; } }

    public bool IsGptWaiting => GptState == ChatGptState.Waiting;
    public bool IsGptSignedIn => GptState == ChatGptState.SignedIn;
    public bool ShowGptSignIn => GptState is not (ChatGptState.Waiting or ChatGptState.SignedIn);
    public bool IsGptPlanOn => IsGptSignedIn && GptPlanUsage && !GptLimitReached;
    public bool IsGptPlanOff => IsGptSignedIn && !GptPlanUsage;
    public bool IsGptLimited => IsGptSignedIn && GptPlanUsage && GptLimitReached;
    public bool IsGptNotEligible => (GptFailure ?? GptState) == ChatGptState.NotEligible;
    public bool HasGptPendingSignOut => GptPendingSignOut;
    /// <summary>"Manage usage" shows whenever the plan is in use: on, or at its limit.</summary>
    public bool ShowGptManage => IsGptSignedIn && GptPlanUsage;
    /// <summary>"Use an API key", the fallback OpenAI offers, whenever the plan can't pay right now.</summary>
    public bool ShowGptUseKey => IsGptSignedIn && (!IsGptPlanOn || IsGptNotEligible);

    public string GptSignInLabel => GptState is ChatGptState.Cancelled or ChatGptState.Failed or ChatGptState.Offline ? "Try again" : "Continue with ChatGPT";

    /// <summary>The signed-in row's Marigold line when the plan can't pay; null when it's in use.</summary>
    public string? GptStatusLine =>
        IsGptPlanOff ? "Plan usage is off, so your plan can't pay for takes."
        : IsGptLimited ? "Your ChatGPT plan's limit is reached."
        : null;
    public bool HasGptStatusLine => GptStatusLine is not null;

    public string? GptError => (GptFailure ?? GptState) switch
    {
        ChatGptState.Cancelled => "Sign-in was cancelled on ChatGPT.",
        ChatGptState.Failed => "ChatGPT didn't finish the sign-in.",
        ChatGptState.Offline => "Couldn't reach ChatGPT. Check your connection.",
        ChatGptState.NotEligible => $"{_gptTurnedDown ?? "This account"}'s ChatGPT plan can't be used in apps.",
        _ => null,
    };
    public bool HasGptError => GptError is not null;

    /// <summary>"No key to paste." next to the button, before anything went wrong.</summary>
    public bool ShowGptHint => GptState == ChatGptState.SignedOut && !GptPendingSignOut;

    public string GptSignOutLine => $"{GptEmail} is signed out when you save.";

    [RelayCommand] Task GptSignIn() => RunGptSignIn(consent: false);

    /// <summary>Plan usage was declined: ask again with prompt=consent, same account.</summary>
    [RelayCommand] Task GptEnablePlan() => RunGptSignIn(consent: true);

    async Task RunGptSignIn(bool consent)
    {
        _gptSignIn?.Cancel();
        var cts = _gptSignIn = new CancellationTokenSource();
        Provider = AiProvider.ChatGpt;
        // The saved connection keeps its issued client id; after Sign out the next sign-in starts afresh.
        var previous = _gptSignedOut ? null
            : _gptToken ?? ChatGptToken.FromJson(ApiKeyProtector.Unprotect((_current?.Invoke() ?? _original).ChatGptTokenProtected));
        GptPendingSignOut = false;
        GptState = ChatGptState.Waiting;
        try
        {
            var account = await SignInWithChatGpt(new ChatGptSignIn(previous, previous is null ? null : GptEmail, consent, url =>
            {
                _gptAuthorizeUrl = url;
                OpenUrl(url);
            }), cts.Token);
            if (_gptSignIn != cts) return;
            _gptToken = account.Token;
            _gptSignedOut = false;
            GptEmail = account.Email;
            GptPlanUsage = account.PlanUsage;
            GptLimitReached = false;
            GptState = ChatGptState.SignedIn;
        }
        catch (OperationCanceledException) { } // Cancel already set the state
        // A sign-in cancelled or restarted meanwhile ends quietly: its late answer must not change anything.
        catch (Exception e) when (_gptSignIn == cts)
        {
            _gptTurnedDown = (e as ChatGptSignInException)?.Email;
            var failed = e switch
            {
                ChatGptSignInException s => s.State,
                HttpRequestException => ChatGptState.Offline,
                _ => ChatGptState.Failed,
            };
            // The saved account is still there (Save keeps it): back to its rows, the failure next to them. A pending sign out keeps its Undo.
            GptPendingSignOut = _gptSignedOut;
            if (HasSavedAccount)
            {
                GptState = ChatGptState.SignedIn;
                GptFailure = failed;
            }
            else GptState = failed;
        }
        catch (Exception) { }
    }

    [RelayCommand]
    void GptCancel()
    {
        StopGptSignIn();
        GptPendingSignOut = _gptSignedOut;
        GptState = HasSavedAccount ? ChatGptState.SignedIn : ChatGptState.SignedOut;
    }

    /// <summary>An account Save would keep: this window's sign-in or the saved one, not signed out.</summary>
    bool HasSavedAccount => (_gptToken is not null || _original.ChatGptTokenProtected is not null) && GptEmail is not null && !_gptSignedOut;

    void StopGptSignIn()
    {
        _gptSignIn?.Cancel();
        _gptSignIn = null;
    }

    [RelayCommand] void GptOpenAgain() { if (_gptAuthorizeUrl is { } url) OpenUrl(url); }
    [RelayCommand] void GptManageUsage() => OpenUrl(GptUsageUrl);

    /// <summary>The fallback OpenAI offers: the player's own API key, on the OpenAI pill.</summary>
    [RelayCommand] void GptUseKey() => Provider = AiProvider.OpenAi;

    [RelayCommand]
    void GptSignOut()
    {
        GptPendingSignOut = _gptSignedOut = true;
        GptLimitReached = false;
        GptState = ChatGptState.SignedOut;
    }

    [RelayCommand]
    void GptUndoSignOut()
    {
        GptPendingSignOut = _gptSignedOut = false;
        GptState = ChatGptState.SignedIn;
    }

    /// <summary>Save with ChatGPT picked needs a signed-in account whose plan may pay.</summary>
    bool BlockChatGptSave()
    {
        if (IsGptSignedIn && GptPlanUsage) return false;
        Error = GptState switch
        {
            ChatGptState.Waiting => "Finish signing in in your browser first.",
            ChatGptState.SignedIn => "Turn on plan usage first, or use an API key.",
            _ => "Continue with ChatGPT first, or use an API key.",
        };
        return true;
    }

    /// <summary>What Save writes for ChatGPT: the connection encrypted like the API key, the email, plan usage, and whether ChatGPT is
    /// the pick. Without a new sign-in it keeps the app's current connection (a take may have refreshed it while this was open).
    /// Only Sign out drops it; a sign-in that failed or was cancelled leaves the saved account as it was.</summary>
    (bool Use, string? Token, string? Email, bool PlanUsage) ChatGptToSave(Settings now)
    {
        if (_gptSignedOut) return (false, null, null, false);
        if (GptState != ChatGptState.SignedIn) return (false, now.ChatGptTokenProtected, now.ChatGptEmail, now.ChatGptPlanUsage);
        return (Provider is { IsChatGpt: true }, _gptToken is not null ? ApiKeyProtector.Protect(_gptToken.ToJson()) : now.ChatGptTokenProtected,
            GptEmail, GptPlanUsage);
    }
}
