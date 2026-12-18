using System.Net.Http;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>
/// "Sign in with GitHub Copilot" in Settings, every stage at 600x720 and 480x720 (scrolled to the AI section) and at full height:
/// nothing cut off, the code and the pills named for screen readers, every visible button reachable by keyboard.
/// SCREENSHOT_DIR keeps them as copilot-&lt;nn&gt;-&lt;stage&gt;-&lt;size&gt;.png.
/// </summary>
[Collection(HeadlessUi.Name)]
public class CopilotSigninScreenshotTests
{
    static readonly Settings Fresh = new() { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder };
    static readonly Settings Saved = Fresh with { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "x" };
    static readonly Settings SavedWithKey = Saved with { AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x" };

    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Pick(SettingsViewModel vm) => vm.IsCopilotProvider = true;
    static void Start(SettingsViewModel vm) { Pick(vm); vm.SignInCommand.Execute(null); Pump(); }
    static void Code(CopilotSigninTests.FakeGitHub gh) { gh.GiveCode(); Pump(); }
    static void Approve(CopilotSigninTests.FakeGitHub gh) { gh.Approve(); Pump(); }

    static readonly (string Stage, Settings Start, Action<SettingsViewModel, CopilotSigninTests.FakeGitHub> Act)[] Stages =
    [
        ("01-fresh", Fresh, (_, _) => { }),
        ("02-picked-signed-out", Fresh, (vm, _) => Pick(vm)),
        ("03-getting-code", Fresh, (vm, _) => Start(vm)),
        ("04-code-shown", Fresh, (vm, gh) => { Start(vm); Code(gh); }),
        ("05-code-copied", Fresh, (vm, gh) => { Start(vm); Code(gh); vm.CopyCodeCommand.Execute(null); }),
        ("06-checking-plan", Fresh, (vm, gh) => { Start(vm); Code(gh); Approve(gh); }),
        ("07-signed-in", Fresh, (vm, gh) => { Start(vm); Code(gh); Approve(gh); gh.HasPlan(); Pump(); }),
        ("08-save-signed-out", Fresh, (vm, _) => { Pick(vm); vm.SaveCommand.Execute(null); }),
        ("09-no-plan", Fresh, (vm, gh) =>
        {
            Start(vm); Code(gh); Approve(gh);
            gh.Plan.SetException(new CopilotSignInException(CopilotState.NoPlan, "example-player")); Pump();
        }),
        ("10-code-expired", Fresh, (vm, gh) => { Start(vm); Code(gh); gh.Approval.SetException(new CopilotSignInException(CopilotState.Expired)); Pump(); }),
        ("11-denied", Fresh, (vm, gh) => { Start(vm); Code(gh); gh.Approval.SetException(new CopilotSignInException(CopilotState.Denied)); Pump(); }),
        ("12-offline", Fresh, (vm, gh) => { Start(vm); gh.Code.SetException(new HttpRequestException("No such host is known.")); Pump(); }),
        ("13-saved-signed-in", Saved, (_, _) => { }),
        ("14-sign-out", Saved, (vm, _) => vm.SignOutCommand.Execute(null)),
        ("15-signed-in-key-picked", SavedWithKey, (vm, _) => vm.IsOpenAi = true),
    ];

    [Fact]
    public Task Every_stage_renders() => ScreenshotTests.Session.Dispatch(() =>
    {
        SettingsWindow.Motion = false; // a frame never catches a card mid-fade
        try
        {
            foreach (var (stage, start, act) in Stages)
            {
                var gh = new CopilotSigninTests.FakeGitHub();
                var vm = gh.Wire(new SettingsViewModel(start) { PendingLabelDelay = TimeSpan.Zero });
                act(vm, gh);
                foreach (var (size, width, full) in new[] { ("600x720", 600.0, false), ("480x720", 480.0, false), ("600-full", 600.0, true) })
                {
                    var w = ScreenshotTests.Open(() => new SettingsWindow { DataContext = vm }, width, 720, full, $"{stage} {size}");
                    gh.Wire(vm); // the window wires the real clipboard; keep the fake
                    Check(w, vm, stage);
                    if (!full)
                    {
                        // The AI section is the last one: scroll it into view, as the player would.
                        var sv = w.GetVisualDescendants().OfType<ScrollViewer>().First();
                        sv.Offset = new Vector(0, sv.Extent.Height);
                        w.UpdateLayout();
                    }
                    ScreenshotTests.Keep(w, $"copilot-{stage}-{size}");
                    w.Close();
                }
            }
        }
        finally { SettingsWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task Closing_settings_mid_sign_in_stops_it() => ScreenshotTests.Session.Dispatch(() =>
    {
        var gh = new CopilotSigninTests.FakeGitHub();
        var vm = gh.Wire(new SettingsViewModel(Fresh) { PendingLabelDelay = TimeSpan.Zero });
        var w = new SettingsWindow { DataContext = vm };
        w.Show();
        Start(vm); Code(gh);
        Assert.True(vm.IsWaiting);
        w.Close();
        Assert.True(gh.Waiting.IsCancellationRequested, "GitHub is still polled for a closed window");
    }, CancellationToken.None);

    static void Check(Window w, SettingsViewModel vm, string stage)
    {
        var pills = w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.GroupName == "provider").ToList();
        Assert.Equal("GitHub Copilot", pills[0].Content);
        Assert.Equal("How the coach reaches an AI", AutomationProperties.GetName((Control)pills[0].GetVisualParent()!));
        Assert.Equal(vm.IsCopilotProvider, pills[0].IsChecked);

        var visible = w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
        var code = visible.OfType<SelectableTextBlock>().SingleOrDefault(t => t.Classes.Contains("code"));
        Assert.Equal(vm.IsWaiting, code is not null);
        if (code is not null)
        {
            Assert.Equal("WDJB-MJHT", code.Text);
            Assert.Equal("Your sign-in code", AutomationProperties.GetName(code));
        }
        Assert.All(visible.OfType<Button>().Where(b => b is not RepeatButton), b => Assert.True(b.IsTabStop && b.Focusable, $"{stage}: {b.Content} not keyboard-reachable"));
        var keyBox = visible.OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "API key");
        Assert.Equal(!vm.IsCopilotProvider && vm.HasProvider, keyBox);
        string[] labels = [.. visible.OfType<Button>().Where(b => b is not RepeatButton).Select(b => b.Content as string ?? "")];
        if (vm.IsSignedIn && vm.IsCopilotProvider) Assert.Contains("Sign out", labels);
        if (vm.IsBusy) Assert.Contains("Cancel", labels);
        if (vm.IsNoPlan) Assert.Contains("See Copilot plans", labels);
        if (vm.HasPendingSignOut) Assert.Contains("Undo", labels);
        // An empty panel left visible still takes its parent's spacing: the gaps then grow past the approved screens.
        Assert.All(w.GetVisualDescendants().OfType<Panel>().Where(p => p.IsEffectivelyVisible && p.GetVisualParent() is StackPanel { Spacing: > 0 }),
            p => Assert.True(p.Bounds.Height > 0, $"{stage}: an empty {p.GetType().Name} ({string.Join(' ', p.Classes)}) adds a gap"));
    }
}
