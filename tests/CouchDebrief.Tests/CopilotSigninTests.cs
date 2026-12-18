using System.Net.Http;
using System.Runtime.Versioning;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>"GitHub Copilot" in Settings: the sign-in states, Save and Sign out. The network steps are fakes the test finishes by hand.</summary>
public class CopilotSigninTests
{
    static readonly CopilotToken Token = new("ghu_plain_token", "ghr_refresh", new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero));
    static readonly Settings Saved = new() { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "saved-token" };
    static readonly Settings SavedWithKey = Saved with { AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" };

    /// <summary>A sign-in whose three network steps finish only when the test says so.</summary>
    internal sealed class FakeGitHub
    {
        public readonly TaskCompletionSource<DeviceCode> Code = new();
        public readonly TaskCompletionSource<CopilotToken> Approval = new();
        public readonly TaskCompletionSource<CopilotAccount> Plan = new();
        public readonly List<string> Opened = [], Copied = [];
        public CancellationToken Waiting; // the sign-in's token while it polls for approval

        public SettingsViewModel Wire(SettingsViewModel vm)
        {
            vm.RequestCode = _ => Code.Task;
            vm.AwaitApproval = (_, ct) => { Waiting = ct; return Approval.Task; };
            vm.CheckPlan = (_, _) => Plan.Task;
            vm.OpenUrl = Opened.Add;
            vm.CopyText = Copied.Add;
            return vm;
        }

        public void GiveCode() => Code.SetResult(new DeviceCode("WDJB-MJHT", "https://github.com/login/device", TimeSpan.FromMinutes(15)));
        public void Approve() => Approval.SetResult(Token);
        public void HasPlan() => Plan.SetResult(new CopilotAccount("example-player"));
    }

    /// <summary>The fakes' answers continue the sign-in on the spot, as the app's dispatcher would. Without this xUnit's own
    /// context would hold them, and wait at the end of the test for a sign-in the test leaves unfinished.</summary>
    static void NoContext() => SynchronizationContext.SetSynchronizationContext(null);

    static (SettingsViewModel Vm, FakeGitHub GitHub) Fresh(Settings? settings = null)
    {
        NoContext();
        var gh = new FakeGitHub();
        return (gh.Wire(new SettingsViewModel(settings ?? new Settings()) { PendingLabelDelay = TimeSpan.Zero }), gh);
    }

    static Settings? SaveOf(SettingsViewModel vm)
    {
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        return saved;
    }

    [Fact]
    public void Picking_copilot_hides_the_key_fields_and_keeps_the_endpoint_and_model()
    {
        var vm = new SettingsViewModel(new Settings());
        var (url, model) = (vm.AiBaseUrl, vm.AiModel);
        vm.IsCopilotProvider = true;
        Assert.False(vm.ShowKeyFields);
        Assert.Equal(CopilotState.SignedOut, vm.State);
        Assert.Equal((url, model), (vm.AiBaseUrl, vm.AiModel));
        Assert.Equal("Uses your own Copilot plan. No key to paste.", vm.CopilotHint);

        var keyed = new SettingsViewModel(SavedWithKey with { UseCopilot = false });
        keyed.IsCopilotProvider = true;
        keyed.IsOpenAi = true; // back to the key: endpoint and model as saved
        Assert.Equal(("https://api.openai.com/v1", "gpt-6-luna"), (keyed.AiBaseUrl, keyed.AiModel));
        Assert.Null(keyed.KeyWarning);
    }

    [Fact]
    public void Sign_in_goes_starting_waiting_checking_signed_in()
    {
        var (vm, gh) = Fresh();
        vm.IsCopilotProvider = true;

        vm.SignInCommand.Execute(null);
        Assert.Equal(CopilotState.Starting, vm.State);
        Assert.Equal("Getting a code…", vm.SignInLabel);
        Assert.False(vm.SignInCommand.CanExecute(null)); // the button is disabled while it runs

        gh.GiveCode();
        Assert.Equal(CopilotState.Waiting, vm.State);
        Assert.Equal("WDJB-MJHT", vm.UserCode);
        Assert.Equal("github.com/login/device", vm.DeviceHost);
        Assert.Empty(gh.Opened); // nothing opens or copies by itself
        Assert.Empty(gh.Copied);
        vm.CopyCodeCommand.Execute(null);
        Assert.Equal(["WDJB-MJHT"], gh.Copied);
        Assert.Equal("Copied", vm.CopyLabel);
        vm.OpenDevicePageCommand.Execute(null);
        Assert.Equal(["https://github.com/login/device"], gh.Opened);

        gh.Approve();
        Assert.Equal(CopilotState.Checking, vm.State);
        Assert.Equal("Checking your Copilot plan…", vm.BusyLine);

        gh.HasPlan();
        Assert.Equal(CopilotState.SignedIn, vm.State);
        Assert.Equal("example-player", vm.CopilotLogin);
        Assert.Equal("Takes count against your Copilot plan.", vm.SignedInLine);
    }

    [Fact]
    public void The_getting_a_code_label_waits_so_a_fast_reply_does_not_flicker()
    {
        NoContext();
        var gh = new FakeGitHub();
        var vm = gh.Wire(new SettingsViewModel(new Settings()) { PendingLabelDelay = Timeout.InfiniteTimeSpan });
        vm.SignInCommand.Execute(null);
        Assert.Equal(CopilotState.Starting, vm.State);
        Assert.Equal("Sign in with GitHub", vm.SignInLabel);
    }

    [Fact]
    public void A_known_plan_is_named_on_the_signed_in_line()
    {
        var (vm, gh) = Fresh();
        vm.SignInCommand.Execute(null);
        gh.GiveCode(); gh.Approve();
        gh.Plan.SetResult(new CopilotAccount("example-player", "Copilot Pro"));
        Assert.Equal("Copilot Pro. Takes count against your plan.", vm.SignedInLine);
    }

    public static TheoryData<string, CopilotState, string, string> Failures => new()
    {
        { "expired", CopilotState.Expired, "The code expired before it was entered.", "Get a new code" },
        { "denied", CopilotState.Denied, "Sign-in was cancelled on GitHub.", "Sign in with GitHub" },
        { "noplan", CopilotState.NoPlan, "example-player has no Copilot plan on GitHub.", "Try again" },
        { "offline", CopilotState.Offline, "Couldn't reach GitHub. Check your connection.", "Try again" },
        { "failed", CopilotState.Failed, "GitHub didn't accept the sign-in.", "Try again" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void Each_failure_has_its_line_and_retry(string how, CopilotState state, string line, string retry)
    {
        var (vm, gh) = Fresh();
        vm.SignInCommand.Execute(null);
        switch (how)
        {
            case "offline": gh.Code.SetException(new HttpRequestException("No such host is known.")); break;
            case "noplan": gh.GiveCode(); gh.Approve(); gh.Plan.SetException(new CopilotSignInException(CopilotState.NoPlan, "example-player")); break;
            default: gh.GiveCode(); gh.Approval.SetException(new CopilotSignInException(state)); break;
        }
        Assert.Equal(state, vm.State);
        Assert.Equal(line, vm.CopilotError);
        Assert.Equal(retry, vm.SignInLabel);
        Assert.True(vm.ShowSignIn);
        Assert.Equal(how == "noplan", vm.IsNoPlan);
        vm.OpenCopilotPlansCommand.Execute(null);
        Assert.Equal(["https://github.com/settings/copilot"], gh.Opened);
    }

    [Fact]
    public void Cancel_stops_the_sign_in_and_a_late_answer_changes_nothing()
    {
        var (vm, gh) = Fresh();
        vm.SignInCommand.Execute(null);
        gh.GiveCode();
        vm.CancelSignInCommand.Execute(null);
        Assert.Equal(CopilotState.SignedOut, vm.State);
        gh.Approval.SetException(new CopilotSignInException(CopilotState.Denied));
        Assert.Equal(CopilotState.SignedOut, vm.State);
    }

    [Fact]
    public void An_unexpected_error_from_the_sdk_is_a_failed_sign_in_not_a_crash()
    {
        var (vm, gh) = Fresh();
        vm.SignInCommand.Execute(null);
        gh.GiveCode(); gh.Approve();
        gh.Plan.SetException(new IOException("runtime went away"));
        Assert.Equal(CopilotState.Failed, vm.State);
        Assert.Equal("Try again", vm.SignInLabel);
    }

    [Fact]
    public void Save_needs_a_signed_in_account_with_copilot_picked()
    {
        var (vm, gh) = Fresh();
        vm.IsCopilotProvider = true;
        Assert.Null(SaveOf(vm));
        Assert.Equal("Sign in with GitHub first, or pick an API key provider.", vm.Error);

        vm.SignInCommand.Execute(null);
        gh.GiveCode();
        Assert.Null(SaveOf(vm));
        Assert.Equal("Finish signing in on GitHub first.", vm.Error);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Signed_in_save_stores_the_token_encrypted_like_the_key_and_leaves_the_key_alone()
    {
        var (vm, gh) = Fresh();
        vm.IsCopilotProvider = true;
        vm.SignInCommand.Execute(null);
        gh.GiveCode(); gh.Approve(); gh.HasPlan();

        var saved = SaveOf(vm);
        Assert.NotNull(saved);
        Assert.True(saved!.UseCopilot);
        Assert.Equal("example-player", saved.CopilotLogin);
        Assert.False(string.IsNullOrEmpty(saved.CopilotTokenProtected));
        Assert.DoesNotContain("ghu_plain_token", saved.CopilotTokenProtected);
        var plain = System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(
            Convert.FromBase64String(saved.CopilotTokenProtected!), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        Assert.Equal(Token, CopilotToken.FromJson(plain)); // DPAPI for this Windows user, exactly like the key
        Assert.Null(saved.AiKeyProtected);

        var (keyed, gh2) = Fresh(SavedWithKey with { UseCopilot = false, CopilotTokenProtected = null, CopilotLogin = null });
        keyed.SignInCommand.Execute(null);
        gh2.GiveCode(); gh2.Approve(); gh2.HasPlan();
        Assert.Equal("x", SaveOf(keyed)!.AiKeyProtected);
    }

    [Fact]
    public void Sign_out_then_a_key_provider_drops_the_token_on_save_and_keeps_the_key()
    {
        var vm = new SettingsViewModel(SavedWithKey);
        Assert.Equal(AiProvider.Copilot, vm.Provider);
        Assert.Equal(CopilotState.SignedIn, vm.State);
        vm.SignOutCommand.Execute(null);
        Assert.Equal("example-player is signed out when you save.", vm.SignOutLine);
        vm.IsOpenAi = true;
        var saved = SaveOf(vm)!;
        Assert.False(saved.UseCopilot);
        Assert.Null(saved.CopilotTokenProtected);
        Assert.Null(saved.CopilotLogin);
        Assert.Equal("x", saved.AiKeyProtected);
    }

    [Fact]
    public void Undo_and_cancel_keep_the_sign_in()
    {
        var vm = new SettingsViewModel(Saved);
        vm.SignOutCommand.Execute(null);
        vm.UndoSignOutCommand.Execute(null);
        Assert.Equal(CopilotState.SignedIn, vm.State);
        Assert.Equal("saved-token", SaveOf(vm)!.CopilotTokenProtected);
    }

    [Fact]
    public void A_key_provider_picked_while_signed_in_keeps_the_token_saved()
    {
        var vm = new SettingsViewModel(SavedWithKey);
        vm.IsOpenAi = true;
        var saved = SaveOf(vm)!;
        Assert.False(saved.UseCopilot);
        Assert.Equal(("saved-token", "example-player"), (saved.CopilotTokenProtected, saved.CopilotLogin));
        Assert.True(new SettingsViewModel(saved) { IsCopilotProvider = true }.IsSignedIn); // picking Copilot again shows the account
    }

    [Fact]
    public void Save_keeps_a_token_the_app_refreshed_while_settings_was_open()
    {
        var app = Saved;
        var vm = new SettingsViewModel(Saved, () => app);
        app = app with { CopilotTokenProtected = "refreshed-token" }; // a take refreshed it; the old pair no longer works
        Assert.Equal("refreshed-token", SaveOf(vm)!.CopilotTokenProtected);
    }

    [Theory]
    [InlineData("noplan")]
    [InlineData("denied")]
    [InlineData("cancelled")]
    public void A_failed_sign_in_keeps_the_saved_account(string how)
    {
        var (vm, gh) = Fresh(SavedWithKey);
        vm.SignInCommand.Execute(null);
        gh.GiveCode();
        switch (how)
        {
            case "noplan": gh.Approve(); gh.Plan.SetException(new CopilotSignInException(CopilotState.NoPlan, "other-account")); break;
            case "denied": gh.Approval.SetException(new CopilotSignInException(CopilotState.Denied)); break;
            case "cancelled": vm.CancelSignInCommand.Execute(null); break;
        }
        vm.IsOpenAi = true;
        var saved = SaveOf(vm);
        Assert.NotNull(saved);
        Assert.Equal(("saved-token", "example-player"), (saved.CopilotTokenProtected, saved.CopilotLogin));
        Assert.False(saved.UseCopilot);
    }

    [Fact]
    public void Sign_out_then_a_failed_sign_in_still_signs_out_on_save()
    {
        var (vm, gh) = Fresh(SavedWithKey);
        vm.IsCopilotProvider = true;
        vm.SignOutCommand.Execute(null);
        vm.SignInCommand.Execute(null);
        gh.Code.SetException(new HttpRequestException("No such host is known."));
        vm.IsOpenAi = true;
        var saved = SaveOf(vm);
        Assert.NotNull(saved);
        Assert.Null(saved.CopilotTokenProtected);
        Assert.Null(saved.CopilotLogin);
    }

    [Fact]
    public void Cancelling_a_retry_after_another_account_had_no_plan_shows_the_saved_account()
    {
        var (vm, gh) = Fresh(Saved);
        vm.SignInCommand.Execute(null);
        gh.GiveCode(); gh.Approve();
        gh.Plan.SetException(new CopilotSignInException(CopilotState.NoPlan, "other-account"));
        Assert.Equal(CopilotState.NoPlan, vm.State);
        var retry = new FakeGitHub();
        retry.Wire(vm);
        vm.SignInCommand.Execute(null); // "Try again"
        retry.GiveCode();
        vm.CancelSignInCommand.Execute(null);
        Assert.Equal(CopilotState.SignedIn, vm.State);
        // Save keeps example-player's token, so it must keep that login with it, not the account GitHub turned down.
        Assert.Equal(("saved-token", "example-player"), (SaveOf(vm)?.CopilotTokenProtected, SaveOf(vm)?.CopilotLogin));
        Assert.Equal("example-player", vm.CopilotLogin);
    }

    [Fact]
    public void Cancelling_a_sign_in_after_sign_out_keeps_the_sign_out()
    {
        var (vm, gh) = Fresh(Saved);
        vm.SignOutCommand.Execute(null);
        vm.SignInCommand.Execute(null);
        gh.GiveCode();
        vm.CancelSignInCommand.Execute(null);
        Assert.Equal(CopilotState.SignedOut, vm.State);
        Assert.True(vm.HasPendingSignOut);
    }
}
