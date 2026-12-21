using System.Net.Http;
using System.Runtime.Versioning;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>"ChatGPT" under "Your plan" in Settings, and what the main window says about it. The browser round trip is a fake the
/// test finishes by hand.</summary>
public class ChatGptSigninTests
{
    const string Email = "mika@example.com";
    static readonly DateTimeOffset Later = new(2026, 12, 21, 13, 0, 0, TimeSpan.Zero);
    internal static ChatGptToken Token(bool plan = true) =>
        new("oaiapp_test", "sub-1", "at-plain-secret", "rt-plain-secret", Later, plan ? "openid offline_access chatgpt.tokens.use.direct" : "openid offline_access");
    internal static readonly Settings Saved = new() { UseChatGpt = true, ChatGptEmail = Email, ChatGptTokenProtected = "saved-token", ChatGptPlanUsage = true };
    static readonly Settings SavedWithKey = Saved with { AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" };

    /// <summary>A browser round trip that finishes only when the test says so.</summary>
    internal sealed class FakeChatGpt
    {
        public TaskCompletionSource<ChatGptAccount> Round = new();
        public readonly List<ChatGptSignIn> Requests = [];
        public readonly List<string> Opened = [];
        public CancellationToken Waiting;

        public SettingsViewModel Wire(SettingsViewModel vm)
        {
            vm.SignInWithChatGpt = (request, ct) =>
            {
                Requests.Add(request);
                Waiting = ct;
                request.OpenBrowser("https://auth.openai.com/api/accounts/authorize?state=s");
                Round = new();
                return Round.Task;
            };
            vm.OpenUrl = Opened.Add;
            return vm;
        }

        public void Finish(bool plan = true) => Round.SetResult(new ChatGptAccount(Email, Token(plan)));
        public void Fail(Exception e) => Round.SetException(e);
    }

    static (SettingsViewModel Vm, FakeChatGpt Ai) Fresh(Settings? settings = null)
    {
        SynchronizationContext.SetSynchronizationContext(null); // the fake's answers continue the sign-in on the spot
        var ai = new FakeChatGpt();
        return (ai.Wire(new SettingsViewModel(settings ?? new Settings())), ai);
    }

    static Settings? SaveOf(SettingsViewModel vm)
    {
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        return saved;
    }

    [Fact]
    public void Picking_chatgpt_hides_the_key_fields_and_keeps_the_key_setup()
    {
        var vm = new SettingsViewModel(SavedWithKey with { UseChatGpt = false, ChatGptTokenProtected = null, ChatGptEmail = null });
        vm.IsChatGptProvider = true;
        Assert.False(vm.ShowKeyFields);
        Assert.Null(vm.KeyWarning);
        Assert.Equal(ChatGptState.SignedOut, vm.GptState);
        Assert.Equal("Continue with ChatGPT", vm.GptSignInLabel);
        Assert.True(vm.ShowGptHint);
        vm.IsOpenAi = true;
        Assert.Equal(("https://api.openai.com/v1", "gpt-6-luna"), (vm.AiBaseUrl, vm.AiModel));
    }

    [Fact]
    public void Continue_waits_for_the_browser_and_cancel_goes_back_without_an_error()
    {
        var (vm, ai) = Fresh();
        vm.IsChatGptProvider = true;
        vm.GptSignInCommand.Execute(null);
        Assert.Equal(ChatGptState.Waiting, vm.GptState);
        Assert.True(vm.IsGptWaiting);
        Assert.Equal(["https://auth.openai.com/api/accounts/authorize?state=s"], ai.Opened); // the browser opened
        vm.GptOpenAgainCommand.Execute(null);
        Assert.Equal(2, ai.Opened.Count);

        vm.GptCancelCommand.Execute(null);
        Assert.True(ai.Waiting.IsCancellationRequested); // the listener closes
        Assert.Equal(ChatGptState.SignedOut, vm.GptState);
        Assert.Null(vm.GptError);
        ai.Fail(new ChatGptSignInException(ChatGptState.Cancelled)); // a late answer changes nothing
        Assert.Equal(ChatGptState.SignedOut, vm.GptState);
    }

    [Fact]
    public void With_plan_usage_granted_the_account_and_its_links_show()
    {
        var (vm, ai) = Fresh();
        vm.GptSignInCommand.Execute(null);
        ai.Finish();
        Assert.Equal(AiProvider.ChatGpt, vm.Provider);
        Assert.Equal(ChatGptState.SignedIn, vm.GptState);
        Assert.Equal(Email, vm.GptEmail);
        Assert.True(vm.GptPlanUsage && vm.IsGptPlanOn && vm.ShowGptManage);
        Assert.False(vm.ShowGptUseKey);
        Assert.Null(vm.GptStatusLine);
        vm.GptManageUsageCommand.Execute(null);
        Assert.Equal("https://chatgpt.com/settings/usage", ai.Opened[^1]);
    }

    [Fact]
    public void Without_plan_usage_save_is_blocked_until_it_is_turned_on_with_consent()
    {
        var (vm, ai) = Fresh();
        vm.IsChatGptProvider = true;
        Assert.Null(SaveOf(vm));
        Assert.Equal("Continue with ChatGPT first, or use an API key.", vm.Error);

        vm.GptSignInCommand.Execute(null);
        Assert.Null(SaveOf(vm));
        Assert.Equal("Finish signing in in your browser first.", vm.Error);
        ai.Finish(plan: false);
        Assert.True(vm.IsGptSignedIn);
        Assert.False(vm.GptPlanUsage);
        Assert.Equal("Plan usage is off, so your plan can't pay for takes.", vm.GptStatusLine);
        Assert.True(vm.IsGptPlanOff && vm.ShowGptUseKey);
        Assert.False(vm.ShowGptManage);
        Assert.Null(SaveOf(vm));
        Assert.Equal("Turn on plan usage first, or use an API key.", vm.Error);

        vm.GptEnablePlanCommand.Execute(null);
        var again = ai.Requests[^1];
        Assert.True(again.Consent);
        Assert.Equal(Token(false), again.Previous); // the same registration and account
        Assert.Equal(Email, again.Email);
        Assert.False(ai.Requests[0].Consent);
        Assert.Null(ai.Requests[0].Previous);
        ai.Finish();
        Assert.NotNull(SaveOf(vm));
    }

    [Fact]
    public void Turning_plan_usage_on_and_saying_no_on_chatgpt_keeps_the_signed_in_account()
    {
        // The account stays saved either way (Save keeps it); Settings must keep showing it rather than a signed-out row.
        var (vm, ai) = Fresh(Saved with { ChatGptPlanUsage = false, UseChatGpt = false });
        vm.IsChatGptProvider = true;
        vm.GptEnablePlanCommand.Execute(null);
        ai.Fail(new ChatGptSignInException(ChatGptState.Cancelled));
        Assert.True(vm.IsGptSignedIn);
        Assert.Equal(Email, vm.GptEmail);
        Assert.True(vm.IsGptPlanOff);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("offline")]
    [InlineData("noteligible")]
    public void A_failed_turn_on_shows_its_line_next_to_the_account_and_keeps_it_on_save(string how)
    {
        var (vm, ai) = Fresh(Saved with { ChatGptPlanUsage = false });
        vm.GptEnablePlanCommand.Execute(null);
        ai.Fail(how switch
        {
            "offline" => new HttpRequestException("No such host is known."),
            "noteligible" => new ChatGptSignInException(ChatGptState.NotEligible, Email),
            _ => new ChatGptSignInException(ChatGptState.Cancelled),
        });
        Assert.True(vm.IsGptSignedIn && vm.IsGptPlanOff);
        Assert.False(vm.ShowGptSignIn);
        Assert.Equal(how switch
        {
            "offline" => "Couldn't reach ChatGPT. Check your connection.",
            "noteligible" => $"{Email}'s ChatGPT plan can't be used in apps.",
            _ => "Sign-in was cancelled on ChatGPT.",
        }, vm.GptError);
        Assert.True(vm.ShowGptUseKey);
        vm.IsOpenAi = true;
        Assert.Equal(("saved-token", Email), (SaveOf(vm)?.ChatGptTokenProtected, SaveOf(vm)?.ChatGptEmail));
        vm.IsChatGptProvider = true;
        vm.GptSignOutCommand.Execute(null);
        Assert.Null(vm.GptError); // a new state clears the old failure
    }

    [Fact]
    public void A_failed_sign_in_after_sign_out_keeps_the_undo()
    {
        var (vm, ai) = Fresh(Saved);
        vm.GptSignOutCommand.Execute(null);
        vm.GptSignInCommand.Execute(null);
        Assert.False(vm.HasGptPendingSignOut);
        ai.Fail(new ChatGptSignInException(ChatGptState.Cancelled));
        Assert.True(vm.HasGptPendingSignOut);
        Assert.Equal(ChatGptState.Cancelled, vm.GptState);
        vm.GptUndoSignOutCommand.Execute(null);
        Assert.True(vm.IsGptSignedIn);
        Assert.Equal("saved-token", SaveOf(vm)!.ChatGptTokenProtected);
    }

    [Fact]
    public void Use_an_api_key_moves_to_openai_key_fields()
    {
        var vm = new SettingsViewModel(Saved with { ChatGptPlanUsage = false });
        vm.GptUseKeyCommand.Execute(null);
        Assert.Equal(AiProvider.OpenAi, vm.Provider);
        Assert.True(vm.ShowKeyFields);
        Assert.Equal("https://api.openai.com/v1", vm.AiBaseUrl);
    }

    public static TheoryData<string, ChatGptState, string> Failures => new()
    {
        { "cancelled", ChatGptState.Cancelled, "Sign-in was cancelled on ChatGPT." },
        { "failed", ChatGptState.Failed, "ChatGPT didn't finish the sign-in." },
        { "offline", ChatGptState.Offline, "Couldn't reach ChatGPT. Check your connection." },
        { "noteligible", ChatGptState.NotEligible, $"{Email}'s ChatGPT plan can't be used in apps." },
        { "unexpected", ChatGptState.Failed, "ChatGPT didn't finish the sign-in." },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void Each_failure_has_its_line_and_way_on(string how, ChatGptState state, string line)
    {
        var (vm, ai) = Fresh();
        vm.GptSignInCommand.Execute(null);
        ai.Fail(how switch
        {
            "offline" => new HttpRequestException("No such host is known."),
            "noteligible" => new ChatGptSignInException(ChatGptState.NotEligible, Email),
            "unexpected" => new IOException("listener died"),
            _ => new ChatGptSignInException(state),
        });
        Assert.Equal(state, vm.GptState);
        Assert.Equal(line, vm.GptError);
        Assert.True(vm.ShowGptSignIn);
        Assert.Equal(state == ChatGptState.NotEligible ? "Continue with ChatGPT" : "Try again", vm.GptSignInLabel);
        Assert.Equal(state == ChatGptState.NotEligible, vm.IsGptNotEligible); // "Use an API key" next to it
    }

    [Fact]
    public void The_plan_limit_shows_in_settings_with_its_links_and_a_new_sign_in_clears_it()
    {
        var (vm, ai) = Fresh(Saved);
        vm.GptLimitReached = true;
        Assert.Equal("Your ChatGPT plan's limit is reached.", vm.GptStatusLine);
        Assert.True(vm.IsGptLimited && vm.ShowGptManage && vm.ShowGptUseKey);
        Assert.False(vm.IsGptPlanOn);
        vm.GptEnablePlanCommand.Execute(null);
        ai.Finish();
        Assert.False(vm.GptLimitReached);
        Assert.Equal(AiProvider.ChatGpt, vm.Provider); // never switched to the key by itself
    }

    [Fact]
    public void Sign_out_waits_for_save_with_undo_and_save_drops_the_tokens_but_keeps_the_key()
    {
        var vm = new SettingsViewModel(SavedWithKey);
        Assert.Equal(AiProvider.ChatGpt, vm.Provider);
        vm.GptSignOutCommand.Execute(null);
        Assert.Equal($"{Email} is signed out when you save.", vm.GptSignOutLine);
        vm.GptUndoSignOutCommand.Execute(null);
        Assert.True(vm.IsGptSignedIn);
        Assert.Equal("saved-token", SaveOf(vm)!.ChatGptTokenProtected);

        vm.GptSignOutCommand.Execute(null);
        vm.IsOpenAi = true;
        var saved = SaveOf(vm)!;
        Assert.False(saved.UseChatGpt);
        Assert.Null(saved.ChatGptTokenProtected);
        Assert.Null(saved.ChatGptEmail);
        Assert.False(saved.ChatGptPlanUsage);
        Assert.Equal("x", saved.AiKeyProtected);
    }

    [Fact]
    public void After_sign_out_the_next_sign_in_starts_a_fresh_registration()
    {
        var (vm, ai) = Fresh(Saved);
        vm.GptSignOutCommand.Execute(null);
        vm.GptSignInCommand.Execute(null);
        Assert.Null(ai.Requests[^1].Previous);
        vm.GptCancelCommand.Execute(null);
        Assert.True(vm.HasGptPendingSignOut); // cancelling keeps the sign out
    }

    [Fact]
    public void A_key_provider_picked_while_signed_in_keeps_the_connection_saved()
    {
        var vm = new SettingsViewModel(SavedWithKey);
        vm.IsOpenAi = true;
        var saved = SaveOf(vm)!;
        Assert.False(saved.UseChatGpt);
        Assert.Equal(("saved-token", Email, true), (saved.ChatGptTokenProtected, saved.ChatGptEmail, saved.ChatGptPlanUsage));
        Assert.False(saved.UseCopilot);
    }

    [Fact]
    public void Save_keeps_a_connection_the_app_refreshed_while_settings_was_open()
    {
        var app = Saved;
        var vm = new SettingsViewModel(Saved, () => app);
        app = app with { ChatGptTokenProtected = "refreshed-token" };
        Assert.Equal("refreshed-token", SaveOf(vm)!.ChatGptTokenProtected);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void A_new_sign_in_is_saved_only_encrypted_for_this_windows_user()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (vm, ai) = Fresh(new Settings { AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" });
        vm.GptSignInCommand.Execute(null);
        ai.Finish();
        var saved = SaveOf(vm)!;
        Assert.True(saved.UseChatGpt);
        Assert.Equal((Email, true), (saved.ChatGptEmail, saved.ChatGptPlanUsage));
        Assert.DoesNotContain("plain-secret", saved.ChatGptTokenProtected);
        var path = Path.Combine(Path.GetTempPath(), $"couch-debrief-{Guid.NewGuid():N}", "settings.json");
        try
        {
            saved.Save(path);
            Assert.DoesNotContain("plain-secret", File.ReadAllText(path));
            Assert.Equal(Token(), ChatGptToken.FromJson(ApiKeyProtector.Unprotect(Settings.Load(path).ChatGptTokenProtected)));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
        Assert.Equal("x", saved.AiKeyProtected); // the API key stays as it was
    }

    [Fact]
    public void An_older_settings_file_without_chatgpt_reads_as_before()
    {
        var path = Path.Combine(Path.GetTempPath(), $"couch-debrief-{Guid.NewGuid():N}", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, """{"AiBaseUrl":"https://api.openai.com/v1","AiModel":"gpt-6-luna","AiKeyProtected":"x","UseCopilot":true,"CopilotLogin":"example-player","CopilotTokenProtected":"t"}""");
            var s = Settings.Load(path);
            Assert.Equal(("x", true, "t"), (s.AiKeyProtected, s.UseCopilot, s.CopilotTokenProtected));
            Assert.False(s.UseChatGpt);
            Assert.Null(s.ChatGptTokenProtected);
            Assert.Equal(AiProvider.Copilot, new SettingsViewModel(s).Provider);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    // ---- the main window ----

    static MainViewModel Home(Settings settings, Func<CancellationToken, Task<string>> answer, Action? openSettings = null, Action? onKey = null)
    {
        var now = new DateTime(2026, 12, 17, 20, 24, 0);
        return new MainViewModel(settings)
        {
            Clock = () => now,
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(now.AddMinutes(-6), false, dc: 4)),
            AskCoach = (_, ct) => answer(ct),
            OpenSettings = openSettings,
            OpenSettingsOnKey = onKey,
            TakeTimeout = TimeSpan.FromSeconds(5),
            Wait = (_, _) => throw new InvalidOperationException("no countdown"),
        };
    }

    [Fact]
    public async Task A_take_at_the_plan_limit_offers_manage_usage_and_the_key_and_never_retries()
    {
        var calls = 0;
        var onKey = 0;
        var vm = Home(Saved, _ => { calls++; throw new CoachTakeException(TakeState.UsedUp); }, onKey: () => onKey++);
        var opened = new List<string>();
        vm.OpenUrl = opened.Add;

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(TakeState.UsedUp, vm.Latest!.TakeState);
        Assert.Equal("Your ChatGPT plan's limit is reached.", vm.HeroNote);
        Assert.Equal("Manage usage", vm.HeroAction);
        Assert.True(vm.HeroKeyAction);
        vm.RunHeroActionCommand.Execute(null);
        Assert.Equal(["https://chatgpt.com/settings/usage"], opened);
        vm.UseApiKeyInsteadCommand.Execute(null);
        Assert.Equal(1, onKey);
        Assert.Equal(1, calls);
        Assert.True(vm.Settings.UseChatGpt); // never switched to the key by itself

        var copilot = Home(new Settings { UseCopilot = true, CopilotTokenProtected = "t" }, _ => throw new CoachTakeException(TakeState.UsedUp));
        await copilot.OnReplaySaved("a.replay");
        Assert.False(copilot.HeroKeyAction); // Copilot's allowance keeps its one line
    }

    [Fact]
    public async Task A_connection_openai_turned_down_asks_to_sign_in_again()
    {
        var opened = 0;
        var vm = Home(Saved, _ => throw new CoachTakeException(TakeState.BadKey), openSettings: () => opened++);
        await vm.OnReplaySaved("a.replay");
        Assert.Equal("ChatGPT signed you out. Sign in again in Settings.", vm.HeroNote);
        Assert.Equal("Sign in again", vm.HeroAction);
        Assert.False(vm.HeroKeyAction);
        vm.RunHeroActionCommand.Execute(null);
        Assert.Equal(1, opened);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task A_refresh_without_plan_usage_saves_it_off_and_the_main_window_asks_to_turn_it_on()
    {
        if (!OperatingSystem.IsWindows()) return;
        var expiring = Token() with { Expires = DateTimeOffset.UtcNow.AddSeconds(10) };
        var settings = Saved with { ChatGptTokenProtected = ApiKeyProtector.Protect(expiring.ToJson()) };
        var asked = 0;
        var saves = 0;
        MainViewModel vm = null!;
        vm = Home(settings, async ct =>
        {
            // The app's wiring: the saved connection, refreshed and saved, then the plan.
            var token = await ChatGptCoach.FreshTokenAsync(vm.Settings, (_, _) => Task.FromResult(Token(plan: false) with { Access = "at-new" }),
                DateTimeOffset.UtcNow, change => { vm.Settings = change(vm.Settings); saves++; return Task.CompletedTask; }, ct);
            asked++;
            return "unused";
        });

        await vm.OnReplaySaved("a.replay");

        Assert.Equal(0, asked); // no plan call without plan usage
        Assert.Equal(1, saves);
        Assert.False(vm.Settings.ChatGptPlanUsage);
        Assert.Equal("at-new", ChatGptToken.FromJson(ApiKeyProtector.Unprotect(vm.Settings.ChatGptTokenProtected))!.Access);
        Assert.Equal(TakeState.NoKey, vm.Latest!.TakeState);
        Assert.Equal("Turn on plan usage in Settings and John has a take on every game.", vm.HeroNote);
        Assert.Equal("Turn on plan usage", vm.HeroAction);
        Assert.True(new SettingsViewModel(vm.Settings).IsGptPlanOff); // Settings opens on "Turn on plan usage"
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task A_fresh_connection_is_used_as_saved_and_a_refused_refresh_signs_out()
    {
        if (!OperatingSystem.IsWindows()) return;
        var settings = Saved with { ChatGptTokenProtected = ApiKeyProtector.Protect(Token().ToJson()) };
        var token = await ChatGptCoach.FreshTokenAsync(settings, (_, _) => throw new InvalidOperationException("no refresh"), Later.AddHours(-1),
            _ => throw new InvalidOperationException("no save"), default);
        Assert.Equal(Token(), token);

        var e = await Assert.ThrowsAsync<CoachTakeException>(() => ChatGptCoach.FreshTokenAsync(settings,
            (_, _) => throw new ChatGptSignInException(ChatGptState.SignedOut), Later, _ => Task.CompletedTask, default));
        Assert.Equal(TakeState.BadKey, e.Kind);
        Assert.Equal(TakeState.BadKey, (await Assert.ThrowsAsync<CoachTakeException>(() => ChatGptCoach.FreshTokenAsync(Saved,
            (_, _) => throw new InvalidOperationException(), Later, _ => Task.CompletedTask, default))).Kind); // "saved-token" isn't a connection
    }

    [Fact]
    public async Task Plan_usage_off_asks_to_turn_it_on_instead_of_adding_a_key()
    {
        var calls = 0;
        var opened = 0;
        var vm = Home(Saved with { ChatGptPlanUsage = false }, _ => { calls++; return Task.FromResult("x"); }, openSettings: () => opened++);
        Assert.True(vm.NeedsKey);
        await vm.OnReplaySaved("a.replay");
        Assert.Equal(0, calls);
        Assert.Equal("Turn on plan usage in Settings and John has a take on every game.", vm.HeroNote);
        Assert.Equal("Turn on plan usage", vm.HeroAction);
        vm.RunHeroActionCommand.Execute(null);
        Assert.Equal(1, opened);
        vm.SetSummary(TakeState.NoKey);
        Assert.Equal("Turn on plan usage in Settings and John sums up every session.", vm.SummaryNote);

        vm.Settings = Saved; // turned on in Settings: the newest game gets its take now
        Assert.False(vm.NeedsKey);
        Assert.True(new MainViewModel(Saved with { ChatGptTokenProtected = null }).NeedsKey);
    }
}
