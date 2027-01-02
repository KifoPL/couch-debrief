using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The update offer: the check on start, John saying it when he has nothing newer to say, and the Settings Version section.</summary>
[Collection(HeadlessUi.Name)]
public class UpdateTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);
    static readonly Settings WithKey = new() { AiModel = "some/model", AiKeyProtected = "x" };
    // Settings shots read the same on every machine (a found player, a fixed folder) and match the approved shots' model.
    static readonly Settings Found = WithKey with { AiModel = "anthropic/claude-sonnet-5.5", PlayerId = "epic:k", PlayerName = "Kestrel", ReplayFolderOverride = @"D:\Games\Rocket League\Demos" };

    sealed class FakeGitHub
    {
        public string? Newer = "0.4.0";
        public Exception? CheckFails, DownloadFails;
        public int Applied, Downloads;
        public Task<string?> Check(CancellationToken _) => CheckFails is { } e ? Task.FromException<string?>(e) : Task.FromResult(Newer);
        public Task Download(Action<int> progress, CancellationToken _)
        {
            Downloads++;
            if (DownloadFails is { } e) { DownloadFails = null; return Task.FromException(e); } // fails once, then works
            progress(42);
            progress(100);
            return Task.CompletedTask;
        }
    }

    static MainViewModel Vm(FakeGitHub github, Func<DateTime>? clock = null) => new(WithKey)
    {
        Clock = clock ?? (() => Now), AppVersion = "0.3.2",
        CheckUpdate = github.Check, DownloadUpdate = github.Download, ApplyUpdate = () => github.Applied++,
        Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(Now.AddMinutes(-6), win: false, dc: 4)),
        AskCoach = (_, _, _) => Task.FromResult("Four double commits. Sit back."),
    };

    [Fact]
    public async Task A_failed_check_stays_off_the_dashboard()
    {
        var vm = Vm(new FakeGitHub { CheckFails = new HttpRequestException("404") }); // the private repo answers 404
        vm.Refresh();
        var usual = vm.Newest().Text;

        await vm.CheckForUpdate();

        Assert.Equal(UpdateStage.Failed, vm.Update);
        Assert.True(vm.CheckFailed);
        Assert.False(vm.JohnUpdates);
        Assert.Equal(usual, vm.Newest().Text);
        Assert.False(vm.Newest().HasAction);
        Assert.Equal("Couldn't check for updates. Trying again next start.", vm.UpdateLine);
        Assert.False(vm.HasUpdateAction); // no "Check now": it checks again next start
    }

    [Fact]
    public async Task Up_to_date_says_so_only_in_settings()
    {
        var vm = Vm(new FakeGitHub { Newer = null });
        await vm.CheckForUpdate();
        Assert.Equal(UpdateStage.None, vm.Update);
        Assert.False(vm.JohnUpdates);
        Assert.Equal("Up to date.", vm.UpdateLine);
    }

    [Fact]
    public async Task A_copy_that_cannot_update_never_checks()
    {
        var vm = new MainViewModel(WithKey) { AppVersion = "0.1.0-dev" };
        await vm.CheckForUpdate();
        Assert.Equal(UpdateStage.None, vm.Update);
        Assert.Equal("Couch Debrief 0.1.0-dev", vm.VersionLine);
    }

    [Fact]
    public void A_run_from_the_build_output_is_not_installed_and_shows_the_build_version()
    {
        Velopack.VelopackApp.Build().Run(); // as Main does first
        var updater = new CouchDebrief.App.Updater();
        Assert.False(updater.IsInstalled);
        var stamped = typeof(CouchDebrief.App.Updater).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single();
        Assert.Equal(stamped.InformationalVersion.Split('+')[0], updater.Version); // the build's version, without the commit
    }

    [Fact]
    public async Task One_click_downloads_then_restarts_into_the_new_version()
    {
        var github = new FakeGitHub();
        var vm = Vm(github);
        vm.Refresh();
        await vm.CheckForUpdate();

        Assert.Equal(UpdateStage.Available, vm.Update);
        Assert.True(vm.JohnUpdates);
        Assert.Equal("Update's out. Version 0.4.0.", vm.Newest().Text);
        Assert.Equal("You're on 0.3.2.", vm.HeroNote);
        Assert.Equal("Update and restart", vm.HeroAction);
        Assert.Equal("smug", vm.HeroPose);
        Assert.Equal(0, github.Downloads); // nothing downloads until the click

        var seen = new List<(UpdateStage, string, bool)>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.UpdateProgress)) seen.Add((vm.Update, vm.Newest().Text, vm.Newest().Downloads)); };
        vm.Press();
        await WaitFor(() => github.Applied > 0);

        Assert.Contains((UpdateStage.Downloading, "Downloading the update.", true), seen);
        Assert.Equal(UpdateStage.Ready, vm.Update);
        Assert.Equal("Update's ready. Version 0.4.0.", vm.Newest().Text);
        Assert.Equal("Version 0.4.0 is ready.", vm.HeroNote);
        Assert.Equal(1, github.Applied);
    }

    [Fact]
    public async Task Downloading_shows_progress_in_johns_note()
    {
        var vm = Vm(new FakeGitHub());
        await vm.CheckForUpdate();
        vm.Update = UpdateStage.Downloading;
        vm.UpdateProgress = 42;
        Assert.Equal("Downloading 0.4.0… 42%", vm.HeroNote);
        Assert.Equal(("watching", "watching"), (vm.HeroPose, vm.JohnReaction));
        Assert.False(vm.Newest().HasAction);
    }

    [Fact]
    public async Task A_failed_download_says_so_and_try_again_finishes_it()
    {
        var github = new FakeGitHub { DownloadFails = new IOException("connection reset") };
        var vm = Vm(github);
        await vm.CheckForUpdate();

        vm.Press();
        await WaitFor(() => vm.Update == UpdateStage.Failed);

        Assert.False(vm.CheckFailed);
        Assert.True(vm.JohnUpdates);
        Assert.Equal("The update didn't download.", vm.Newest().Text);
        Assert.Equal("The download of 0.4.0 stopped.", vm.HeroNote);
        Assert.Equal("Try again", vm.HeroAction);
        Assert.Equal("shocked", vm.HeroPose);
        Assert.Equal(0, github.Applied);

        vm.Press();
        await WaitFor(() => github.Applied > 0);
        Assert.Equal(2, github.Downloads);
    }

    [Fact]
    public async Task A_take_wins_the_bubble_and_the_offer_comes_back_after()
    {
        var clock = Now;
        var vm = Vm(new FakeGitHub(), () => clock);
        await vm.CheckForUpdate();
        await vm.OnReplaySaved("a.replay");

        Assert.True(vm.HeroTakes);
        Assert.False(vm.JohnUpdates);
        Assert.Equal("Four double commits. Sit back.", vm.Newest().Text);
        Assert.Equal("Version 0.4.0 is out.", vm.UpdateLine); // Settings still offers it

        clock = Now.AddMinutes(46); // the take's 45 minutes are up
        vm.Refresh();
        Assert.True(vm.JohnUpdates);
        Assert.Equal("Update's out. Version 0.4.0.", vm.Newest().Text);
    }

    static readonly (string Name, UpdateStage Stage, bool CheckFailed, int Progress, string Line)[] Stages =
    [
        ("01-checking", UpdateStage.Checking, false, 0, "Checking for updates…"),
        ("02-available", UpdateStage.Available, false, 0, "Version 0.4.0 is out."),
        ("03-downloading", UpdateStage.Downloading, false, 42, "Downloading 0.4.0… 42%"),
        ("04-ready", UpdateStage.Ready, false, 100, "Version 0.4.0 is ready."),
        ("05-download-failed", UpdateStage.Failed, false, 0, "The download of 0.4.0 stopped."),
        ("06-check-failed", UpdateStage.Failed, true, 0, "Couldn't check for updates. Trying again next start."),
        ("07-up-to-date", UpdateStage.None, false, 0, "Up to date."),
    ];

    static void Set(MainViewModel vm, UpdateStage stage, bool checkFailed, int progress)
    {
        vm.NewVersion = "0.4.0";
        vm.UpdateProgress = progress;
        vm.CheckFailed = checkFailed;
        vm.Update = stage;
    }

    static string Text(Avalonia.Controls.Window w, string text) =>
        w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)
            .FirstOrDefault(t => t == text) ?? "";

    /// <summary>Every stage on the dashboard at the fold and narrow, with nothing past the right edge.</summary>
    [Fact]
    public Task Dashboard_renders_every_stage() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = new MainViewModel(WithKey)
            {
                History = DashboardFixture.History(Now), Clock = () => Now, AppVersion = "0.3.2",
                PlaySessions = [new(Now.AddHours(-3), Now.AddHours(-2))],
                CheckUpdate = _ => Task.FromResult<string?>("0.4.0"),
            };
            vm.Refresh();
            var usual = vm.Newest().Text;
            foreach (var (name, stage, failed, progress, _) in Stages)
            {
                Set(vm, stage, failed, progress);
                var expected = vm.JohnUpdates ? vm.Newest().Text : usual;
                Assert.Equal(stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.Ready || stage == UpdateStage.Failed && !failed, vm.JohnUpdates);
                foreach (var (size, width) in new[] { ("960x680", 960.0), ("720x680", 720.0) })
                {
                    var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"update {name} {size}");
                    Assert.Equal(expected, Text(w, expected));
                    var bars = w.GetVisualDescendants().OfType<Avalonia.Controls.ProgressBar>().Where(p => p.IsEffectivelyVisible).ToList();
                    Assert.Equal(stage == UpdateStage.Downloading ? 1 : 0, bars.Count);
                    foreach (var bar in bars) { Assert.False(bar.IsIndeterminate); Assert.Equal(42, bar.Value); }
                    ScreenshotTests.Keep(w, $"update-{name}-{size}");
                    w.Close();
                }
            }
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>Settings: the version and the one update line for every stage, its action, and the version alone when this copy can't update.</summary>
    [Fact]
    public Task Settings_shows_the_version_and_every_stage() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(WithKey) { AppVersion = "0.3.2", CheckUpdate = _ => Task.FromResult<string?>(null) };
        foreach (var (name, stage, failed, progress, line) in Stages)
        {
            Set(vm, stage, failed, progress);
            var w = ScreenshotTests.Open(() => new SettingsWindow { DataContext = new SettingsViewModel(Found) { Updates = vm, Section = SettingsSection.App } }, 600, 720, true, $"settings {name}");
            Assert.Equal("Couch Debrief 0.3.2", Text(w, "Couch Debrief 0.3.2"));
            Assert.Equal(line, Text(w, line));
            var action = w.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Where(b => b.IsEffectivelyVisible)
                .Select(b => b.Content as string).FirstOrDefault(c => c is "Update and restart" or "Try again");
            Assert.Equal(vm.HasUpdateAction ? vm.UpdateAction : null, action);
            ScreenshotTests.Keep(w, $"settings-{name}-600-full");
            w.Close();
        }

        var source = new MainViewModel(WithKey) { AppVersion = "0.1.0-dev" }; // run from source: no check, no update line
        var alone = ScreenshotTests.Open(() => new SettingsWindow { DataContext = new SettingsViewModel(Found) { Updates = source, Section = SettingsSection.App } }, 600, 720, true, "settings from source");
        Assert.Equal("Couch Debrief 0.1.0-dev", Text(alone, "Couch Debrief 0.1.0-dev"));
        Assert.Equal("", Text(alone, "Up to date."));
        alone.Close();
    }, CancellationToken.None);

    static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
