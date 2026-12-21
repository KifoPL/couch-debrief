using System.Net.Http;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>
/// "Continue with ChatGPT" in Settings, every stage at 600x720 and 480x720 (scrolled to the AI section) and at full height, and the
/// main window's ChatGPT notes at 960x680 and 720x680: nothing cut off, no card, every visible button reachable by keyboard.
/// SCREENSHOT_DIR keeps them as chatgpt-&lt;nn&gt;-&lt;stage&gt;-&lt;size&gt;.png and main-&lt;nn&gt;-&lt;stage&gt;-&lt;size&gt;.png.
/// </summary>
[Collection(HeadlessUi.Name)]
public class ChatGptSigninScreenshotTests
{
    static readonly Settings Fresh = new() { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder };
    static readonly Settings Saved = Fresh with { UseChatGpt = true, ChatGptEmail = "mika.flips@gmail.com", ChatGptTokenProtected = "x", ChatGptPlanUsage = true };
    static readonly Settings SavedPlanOff = Saved with { ChatGptPlanUsage = false };

    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Pick(SettingsViewModel vm) => vm.IsChatGptProvider = true;
    static void Start(SettingsViewModel vm) { Pick(vm); vm.GptSignInCommand.Execute(null); Pump(); }
    static void Finish(ChatGptSigninTests.FakeChatGpt ai, bool plan = true) { ai.Finish(plan); Pump(); }
    static void Fail(ChatGptSigninTests.FakeChatGpt ai, Exception e) { ai.Fail(e); Pump(); }

    static readonly (string Stage, Settings Start, Action<SettingsViewModel, ChatGptSigninTests.FakeChatGpt> Act)[] Stages =
    [
        ("01-fresh", Fresh, (_, _) => { }),
        ("02-picked-signed-out", Fresh, (vm, _) => Pick(vm)),
        ("03-browser-waiting", Fresh, (vm, _) => Start(vm)),
        ("04-signed-in-plan-on", Fresh, (vm, ai) => { Start(vm); Finish(ai); }),
        ("05-plan-usage-off", Fresh, (vm, ai) => { Start(vm); Finish(ai, plan: false); }),
        ("06-turning-plan-on", SavedPlanOff, (vm, _) => { vm.GptEnablePlanCommand.Execute(null); Pump(); }),
        ("07-plan-limit-reached", Saved, (vm, _) => vm.GptLimitReached = true),
        ("08-cancelled-on-chatgpt", Fresh, (vm, ai) => { Start(vm); Fail(ai, new ChatGptSignInException(ChatGptState.Cancelled)); }),
        ("09-sign-in-failed", Fresh, (vm, ai) => { Start(vm); Fail(ai, new ChatGptSignInException(ChatGptState.Failed)); }),
        ("10-offline", Fresh, (vm, ai) => { Start(vm); Fail(ai, new HttpRequestException("No such host is known.")); }),
        ("11-not-eligible", Fresh, (vm, ai) => { Start(vm); Fail(ai, new ChatGptSignInException(ChatGptState.NotEligible, "mika.flips@gmail.com")); }),
        ("12-save-signed-out", Fresh, (vm, _) => { Pick(vm); vm.SaveCommand.Execute(null); }),
        ("13-saved-signed-in", Saved, (_, _) => { }),
        ("14-sign-out-pending", Saved, (vm, _) => vm.GptSignOutCommand.Execute(null)),
        ("15-use-api-key", SavedPlanOff, (vm, _) => vm.GptUseKeyCommand.Execute(null)),
        ("16-turning-plan-on-declined", SavedPlanOff, (vm, ai) =>
        {
            vm.GptEnablePlanCommand.Execute(null); Pump();
            Fail(ai, new ChatGptSignInException(ChatGptState.Cancelled));
        }),
    ];

    [Fact]
    public Task Every_stage_renders() => ScreenshotTests.Session.Dispatch(() =>
    {
        SettingsWindow.Motion = false; // a frame never catches a line mid-fade
        try
        {
            foreach (var (stage, start, act) in Stages)
            {
                var ai = new ChatGptSigninTests.FakeChatGpt();
                var vm = ai.Wire(new SettingsViewModel(start));
                act(vm, ai);
                foreach (var (size, width, full) in new[] { ("600x720", 600.0, false), ("480x720", 480.0, false), ("600-full", 600.0, true) })
                {
                    var w = ScreenshotTests.Open(() => new SettingsWindow { DataContext = vm }, width, 720, full, $"{stage} {size}");
                    ai.Wire(vm);
                    Check(w, vm, stage);
                    if (!full)
                    {
                        // The AI section sits near the end: scroll it into view, as the player would.
                        var sv = w.GetVisualDescendants().OfType<ScrollViewer>().First();
                        sv.Offset = new Vector(0, sv.Extent.Height);
                        w.UpdateLayout();
                    }
                    ScreenshotTests.Keep(w, $"chatgpt-{stage}-{size}");
                    w.Close();
                }
            }
        }
        finally { SettingsWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task Closing_settings_mid_sign_in_closes_the_listener() => ScreenshotTests.Session.Dispatch(() =>
    {
        var ai = new ChatGptSigninTests.FakeChatGpt();
        var vm = ai.Wire(new SettingsViewModel(Fresh));
        var w = new SettingsWindow { DataContext = vm };
        w.Show();
        Start(vm);
        Assert.True(vm.IsGptWaiting);
        w.Close();
        Assert.True(ai.Waiting.IsCancellationRequested, "the callback listener still runs for a closed window");
    }, CancellationToken.None);

    static void Check(Window w, SettingsViewModel vm, string stage)
    {
        ScreenshotTests.CheckProviderPills(w);
        var chatGpt = w.GetVisualDescendants().OfType<RadioButton>().Single(r => r.GroupName == "provider" && (string?)r.Content == "ChatGPT");
        Assert.Equal(vm.IsChatGptProvider, chatGpt.IsChecked);

        var visible = w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
        Assert.All(visible.OfType<Button>().Where(b => b is not RepeatButton), b => Assert.True(b.IsTabStop && b.Focusable, $"{stage}: {b.Content} not keyboard-reachable"));
        Assert.Equal(vm.ShowKeyFields, visible.OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "API key"));
        // Lines, no cushion card: no "who" card holds the ChatGPT or Copilot states (the "You" section keeps its own).
        Assert.DoesNotContain(visible.OfType<Border>().Where(b => b.Classes.Contains("who")).SelectMany(b => b.GetVisualDescendants().OfType<Button>()),
            b => b.Command is { } c && (c == vm.GptSignOutCommand || c == vm.GptCancelCommand || c == vm.SignOutCommand || c == vm.CancelSignInCommand));
        string[] labels = [.. visible.OfType<Button>().Where(b => b is not RepeatButton).Select(b => b.Content as string ?? "")];
        if (vm.IsChatGptProvider && vm.ShowGptSignIn) Assert.Contains(vm.GptSignInLabel, labels);
        if (vm.IsGptWaiting) { Assert.Contains("Open it again", labels); Assert.Contains("Cancel", labels); }
        if (vm.IsChatGptProvider && vm.IsGptSignedIn) Assert.Contains("Sign out", labels);
        if (vm.IsChatGptProvider && vm.ShowGptManage) Assert.Contains("Manage usage", labels);
        if (vm.IsChatGptProvider && vm.IsGptPlanOff) Assert.Contains("Turn on plan usage", labels);
        if (vm.IsChatGptProvider && (vm.ShowGptUseKey || vm.IsGptNotEligible)) Assert.Contains("Use an API key", labels);
        if (vm.HasGptPendingSignOut) Assert.Contains("Undo", labels);
        // An empty panel left visible still takes its parent's spacing: the gaps then grow past the approved screens.
        Assert.All(w.GetVisualDescendants().OfType<Panel>().Where(p => p.IsEffectivelyVisible && p.GetVisualParent() is StackPanel { Spacing: > 0 }),
            p => Assert.True(p.Bounds.Height > 0, $"{stage}: an empty {p.GetType().Name} ({string.Join(' ', p.Classes)}) adds a gap"));
    }

    /// <summary>The main window when a take hits the plan's limit (429), when ChatGPT signed the player out (401), and with plan usage off.</summary>
    [Fact]
    public Task Main_window_stages_render() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var now = new DateTime(2026, 12, 17, 20, 30, 0);
            foreach (var (stage, state) in new[] { ("16-take-plan-limit", TakeState.UsedUp), ("17-take-signed-out", TakeState.BadKey), ("18-take-plan-usage-off", TakeState.NoKey) })
            {
                var clock = now;
                var game = DashboardFixture.Game(new(2026, 12, 17, 20, 24, 0), win: false, dc: 4);
                var vm = new MainViewModel(state == TakeState.NoKey ? SavedPlanOff : Saved)
                {
                    History = DashboardFixture.HistoryWithPast(now), Clock = () => clock, GameRunning = true,
                    PlaySessions = [new(now.AddMinutes(-41), now)],
                    Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game),
                    AskCoach = (_, _) => throw new CoachTakeException(state),
                };
                clock = Dashboard.PlayedAt(game)!.Value;
                var saving = vm.OnReplaySaved("0");
                while (!saving.IsCompleted) Dispatcher.UIThread.RunJobs();
                clock = now;
                vm.Refresh();
                Assert.Equal(state, vm.Latest!.TakeState);
                foreach (var (size, width) in new[] { ("960x680", 960.0), ("720x680", 720.0) })
                {
                    var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"main {stage} {size}");
                    string[] links = [.. w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("link")).Select(b => b.Content as string ?? "")];
                    Assert.Contains(vm.HeroAction, links);
                    Assert.Equal(state == TakeState.UsedUp, links.Contains("Use an API key"));
                    ScreenshotTests.Keep(w, $"main-{stage}-{size}");
                    w.Close();
                }
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
