using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>
/// Every stage of the Copilot download, in Settings at 600 and 480 wide and on the dashboard at 960 and 720: the line is there,
/// nothing is cut off, every visible button is reachable by keyboard. SCREENSHOT_DIR keeps them as copilot-download-&lt;stage&gt;-&lt;size&gt;.png.
/// </summary>
[Collection(HeadlessUi.Name)]
public class CopilotDownloadScreenshotTests
{
    static readonly Settings Fresh = new() { PlayerId = "epic:k", PlayerName = "Kestrel", ReplayFolderOverride = ScreenshotTests.FakeReplayFolder };
    static readonly Settings Saved = Fresh with { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "x" };
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    static void Pump() => Dispatcher.UIThread.RunJobs();

    sealed class Screens(Settings settings, bool ready = false)
    {
        public readonly CopilotRuntimeTests.World World = new(settings, ready, history: DashboardFixture.HistoryWithPast(Now));
        public readonly CopilotSigninTests.FakeGitHub Hub = new();
        public CopilotRuntime Runtime => World.Runtime;
        SettingsViewModel? _vm;
        public SettingsViewModel Vm
        {
            get
            {
                if (_vm is not null) return _vm;
                _vm = Hub.Wire(new SettingsViewModel(settings) { Runtime = World.Runtime, PendingLabelDelay = TimeSpan.Zero });
                _vm.SetPlayers([new("epic:k", "Kestrel", "Epic", 14, 15)], "epic:k");
                _vm.IsCopilotProvider = true;
                return _vm;
            }
        }

        public void Download() { Runtime.StartCommand.Execute(null); Pump(); }
        public void Auto() { World.Main.FetchRuntimeIfNeeded(); Pump(); }
        public void At(RuntimeStage stage, int percent = 100) { World.At(stage, percent); Pump(); }
        public void Done() { World.Done(); Pump(); }
        public void Fail(RuntimeProblem p) { World.Fail(p); Pump(); }
        public void Try() { World.Main.RunHeroActionCommand.Execute(null); Pump(); }
        public void Remove() { Vm.AskRemoveCommand.Execute(null); Vm.RemoveRuntimeCommand.Execute(null); Pump(); }
        public void Save() { var s = World.Save(); while (!s.IsCompleted) Pump(); Pump(); }

        public void Settings(string stage, params string[] says) => Shoot(stage, () => new SettingsWindow { DataContext = Vm }, 720, [600, 480], says);
        public void Dashboard(string stage, params string[] says) => Shoot(stage, () => new MainWindow { DataContext = World.Main }, 680, [960, 720], says);
    }

    static Task Render(Action act) => ScreenshotTests.Session.Dispatch(() =>
    {
        SettingsWindow.Motion = MainWindow.Motion = false;
        try { act(); }
        finally { SettingsWindow.Motion = MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task A_fresh_player_downloads_then_signs_in() => Render(() =>
    {
        var s = new Screens(Fresh);
        s.Settings("fresh-01-not-installed", "Download · 112 MB", "From GitHub, once. Then you sign in.");
        s.Vm.SaveCommand.Execute(null);
        s.Settings("fresh-02-save-too-early", "Download Copilot and sign in first, or pick another provider.");
        s.Download(); s.At(RuntimeStage.Downloading, 42);
        s.Settings("fresh-03-downloading", "Downloading… 42%");
        s.At(RuntimeStage.Verifying);
        s.Settings("fresh-04-verifying", "Verifying…");
        s.At(RuntimeStage.Installing);
        s.Settings("fresh-05-installing", "Installing…");
        s.Done();
        s.Settings("fresh-06-installed", "Sign in with GitHub", "Installed v1.0.128", "Remove");
        s.Vm.SignInCommand.Execute(null); Pump(); s.Hub.GiveCode(); Pump();
        s.Settings("fresh-07-code", "WDJB-MJHT");
        s.Hub.Approve(); Pump();
        s.Settings("fresh-08-checking-plan", "Checking your Copilot plan…");
        s.Hub.HasPlan(); Pump();
        s.Settings("fresh-09-signed-in", "Takes count against your Copilot plan.", "Remove download");

        s = new Screens(Fresh);
        s.Download(); s.At(RuntimeStage.Downloading, 42); s.Runtime.CancelCommand.Execute(null); Pump();
        s.Settings("cancel-01-cancelled", "Download · 112 MB");
    });

    [Fact]
    public Task Each_failure_shows_its_line() => Render(() =>
    {
        var n = 0;
        foreach (var problem in new[] { RuntimeProblem.Offline, RuntimeProblem.Stalled, RuntimeProblem.DiskFull, RuntimeProblem.Mismatch })
        {
            var s = new Screens(Fresh);
            s.Download(); s.At(RuntimeStage.Downloading, 37); s.Fail(problem);
            s.Settings($"fail-0{++n}-{problem.ToString().ToLowerInvariant()}", s.Runtime.Error!, "Try again");
            if (n < 4) continue;
            s.Download(); s.At(RuntimeStage.Downloading, 8);
            s.Settings("fail-05-trying-again", "Downloading… 8%");
        }
        var gone = new Screens(Saved);
        gone.Auto(); gone.Fail(RuntimeProblem.Vanished);
        gone.Settings("fail-06-vanished", gone.Runtime.Error!, "Try again");
        gone.Dashboard("fail-07-vanished-dashboard", gone.Runtime.Error!, "Try again");
    });

    [Fact]
    public Task Remove_asks_first() => Render(() =>
    {
        var s = new Screens(Fresh, ready: true);
        s.Vm.AskRemoveCommand.Execute(null);
        s.Settings("remove-01-confirm", "Remove 287 MB", "Keep it");
        s.Remove();
        s.Settings("remove-02-removed", "Download · 112 MB");

        s = new Screens(Saved, ready: true);
        s.World.InUse = true;
        s.Vm.AskRemoveCommand.Execute(null);
        s.Settings("remove-03-signed-in-confirm", "Remove Copilot's files? You stay signed in, but takes stop.", "Remove 287 MB", "Keep it");
        s.Remove();
        s.Settings("remove-04-signed-in-removed-in-use", "Use Copilot again", "The files go when Couch Debrief restarts.");
        s.Dashboard("remove-05-dashboard", "Copilot is removed, so John has no takes.", "Use Copilot again");
    });

    [Fact]
    public Task A_player_who_just_updated_keeps_their_sign_in() => Render(() =>
    {
        var s = new Screens(Saved);
        s.Auto(); s.At(RuntimeStage.Downloading, 42);
        s.Settings("updated-01-settings-downloading", "Copilot is a separate download now. You stay signed in.", "Downloading… 42%");
        s.Dashboard("updated-02-dashboard-downloading", "Downloading Copilot… 42%");
        s.Save();
        s.Dashboard("updated-03-dashboard-take-waits", "Downloading Copilot… 42%. John's take comes right after.");
        s.At(RuntimeStage.Installing);
        s.Settings("updated-04-settings-installing", "Installing…");
        s.Dashboard("updated-05-dashboard-installing", "Installing Copilot… John's take comes right after.");
        s.Done();
        s.Settings("updated-06-settings-ready", "Takes count against your Copilot plan.", "Remove download");
        Assert.True(s.World.Main.HeroTakes);
        s.Dashboard("updated-07-dashboard-take", s.World.Main.Latest!.Take);

        s = new Screens(Saved);
        s.Auto(); s.At(RuntimeStage.Downloading, 12); s.Save(); s.Fail(RuntimeProblem.Offline);
        s.Settings("updated-08-settings-offline", s.Runtime.Error!, "Try again");
        s.Dashboard("updated-09-dashboard-offline", "Copilot didn't download: couldn't reach GitHub.", "Try again");
        s.Try(); s.At(RuntimeStage.Downloading, 5); s.Fail(RuntimeProblem.DiskFull);
        s.Dashboard("updated-10-dashboard-disk-full", "Copilot needs 470 MB free on C: to install.", "Try again");
        s.Try(); s.At(RuntimeStage.Downloading, 5); s.Runtime.CancelCommand.Execute(null); Pump();
        s.Settings("updated-11-settings-cancelled", "Copilot isn't downloaded, so there are no takes.", "Download · 112 MB");
        s.Dashboard("updated-12-dashboard-cancelled", "Copilot isn't downloaded, so John has no takes.", "Download · 112 MB");
    });

    static void Shoot(string stage, Func<Window> make, double height, double[] widths, string[] says)
    {
        foreach (var width in widths)
        {
            var w = ScreenshotTests.Open(make, width, height, full: false, $"{stage} {width}");
            if (w is SettingsWindow s) { s.FindControl<StackPanel>("CoachSection")!.BringIntoView(); Pump(); w.UpdateLayout(); }
            var visible = w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();
            var texts = visible.Select(c => c switch { TextBlock t => t.Text, Button b => b.Content as string, _ => null }).ToHashSet();
            Assert.All(says, line => Assert.True(texts.Contains(line), $"{stage}: no \"{line}\" in {string.Join(" | ", texts)}"));
            Assert.All(visible.OfType<Button>().Where(b => b is not RepeatButton), b => Assert.True(b.IsTabStop && b.Focusable, $"{stage}: {b.Content} not keyboard-reachable"));
            // An empty panel left visible still takes its parent's spacing: the gaps then grow past the approved screens.
            Assert.All(visible.OfType<Panel>().Where(p => p.GetVisualParent() is StackPanel { Spacing: > 0 }),
                p => Assert.True(p.Bounds.Height > 0, $"{stage}: an empty {p.GetType().Name} adds a gap"));
            if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not null)
                for (var i = 0; i < 15; i++) { Pump(); Thread.Sleep(10); } // the SVGs load on a pool thread
            w.UpdateLayout();
            ScreenshotTests.Keep(w, $"copilot-download-{stage}-{width}x{height}");
            w.DataContext = null; // closing Settings lets go of the runtime; the next size still shows it
            w.Close();
        }
    }
}
