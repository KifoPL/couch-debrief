using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Settings in sections (#126): what changes in a section while the player looks at another one, and what Cancel and a second Save leave behind.</summary>
[Collection(HeadlessUi.Name)]
public class SettingsSectionsStateTests
{
    static readonly Settings Saved = new()
    {
        ReplayFolderOverride = ScreenshotTests.FakeReplayFolder, PlayerId = "epic:k", PlayerName = "Kestrel", DetectedPlayerId = "epic:k", SaveReminder = true, SaveReminderAsked = true,
        StartupAsked = true, AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x", ShowMe = true,
    };
    static readonly PlayerIdentity.Candidate[] Found = [new("epic:k", "Kestrel", "Epic", 14, 15), new("76561198000000002", "nightowl_rl", "Steam", 11, 15)];
    static readonly SettingsSection[] All = Enum.GetValues<SettingsSection>();

    static MainViewModel Home(Settings s) => new(s) { AppVersion = "0.5.1", CheckUpdate = _ => Task.FromResult<string?>(null), StatsApi = StatsApiStage.Connected };
    static Task Ui(Action act) => ScreenshotTests.Session.Dispatch(act, CancellationToken.None);
    static void Pump() { for (var i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }
    static SettingsWindow Open(SettingsViewModel vm, double width = 860, double height = 720)
    {
        var w = new SettingsWindow { DataContext = vm, Width = width, Height = height };
        w.Show(); Pump(); w.UpdateLayout();
        return w;
    }
    static void Go(Window w, SettingsSection s) { ((SettingsViewModel)w.DataContext!).Section = s; Pump(); w.UpdateLayout(); }
    static List<T> Shown<T>(Window w) where T : Control => [.. w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible)];
    static List<string?> Words(Window w) => [.. Shown<TextBlock>(w).Select(t => t.Inlines is { Count: > 0 } runs ? string.Concat(runs.OfType<Run>().Select(r => r.Text)) : t.Text)];

    /// <summary>Nothing in the open section may run past the window or be cut in height, whatever state it is in.</summary>
    static void Fits(Window w, string what)
    {
        foreach (var t in Shown<TextBlock>(w).Where(t => t.Bounds.Width > 0))
        {
            var right = t.TranslatePoint(new(t.Bounds.Width, 0), w)!.Value.X;
            Assert.True(right <= w.Bounds.Width + 0.5, $"{what}: \"{t.Text}\" ends at {right}");
            Assert.True(t.Bounds.Height >= t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - 0.5, $"{what}: \"{t.Text}\" clipped");
        }
    }

    [Fact]
    public Task Cancel_after_edits_in_every_section_saves_nothing() => Ui(() =>
    {
        var main = Home(Saved);
        var vm = new SettingsViewModel(main.Settings, () => main.Settings) { Updates = main, FolderExists = _ => true };
        vm.SetPlayers(Found, "epic:k");
        var (saved, cancelled) = (false, false);
        vm.Saved += _ => saved = true;
        vm.Cancelled += () => cancelled = true;
        var w = Open(vm);
        vm.ChooseCommand.Execute(vm.Players[1]); vm.ReplayFolder = @"E:\Demos"; vm.PlayerPronouns = PlayerPronouns.They;
        Go(w, SettingsSection.RocketLeague); vm.SaveReminder = false; vm.ShowMe = false; vm.ReminderVolume = 20;
        Go(w, SettingsSection.Coach); vm.Coach = CoachId.Tm8; vm.CoachFirstName = "Agnes";
        Go(w, SettingsSection.Ai); vm.IsGemini = true; vm.NewApiKey = "typed"; vm.ForgetKeyCommand.Execute(null);
        Go(w, SettingsSection.App); vm.StartWithWindows = false;
        vm.CancelCommand.Execute(null);
        w.Close();
        Assert.Equal((false, true), (saved, cancelled));
        Assert.Equal(Saved, main.Settings);
    });

    /// <summary>A refused Save keeps every edit, and the next one writes them all.</summary>
    [Fact]
    public Task The_Save_after_a_refused_one_writes_every_edit() => Ui(() =>
    {
        var was = Saved with { SaveReminder = false, ShowMe = false };
        var locked = true;
        var main = new MainViewModel(was);
        main = new MainViewModel(was) { ApplySettings = s => locked ? (StatsApiSetupResult.Locked, main.Settings) : (StatsApiSetupResult.Ok, s) };
        var vm = new SettingsViewModel(was, () => main.Settings) { Updates = main, FolderExists = _ => true };
        vm.SetPlayers(Found, "epic:k");
        Settings? saved = null;
        vm.Saved += s => saved = s;
        var w = Open(vm);
        vm.ReplayFolder = @"E:\Demos";
        Go(w, SettingsSection.Coach); vm.CoachFirstName = "Agnes"; vm.Coach = CoachId.Tm8;
        Go(w, SettingsSection.App); vm.StartWithWindows = false;
        Go(w, SettingsSection.RocketLeague); vm.SaveReminder = true; vm.ReminderVolume = 35;
        Go(w, SettingsSection.App);
        vm.SaveCommand.Execute(null); Pump();
        Assert.Null(saved);
        foreach (var s in All) Go(w, s);
        locked = false;
        vm.SaveCommand.Execute(null);
        w.Close();
        Assert.Equal(was with { ReplayFolderOverride = @"E:\Demos", CoachFirstName = "Agnes", Coach = CoachId.Tm8, StartWithWindows = false, SaveReminder = true, ReminderVolume = 35 }, saved);
    });

    /// <summary>A sign-in goes on while the player looks at another section, and its answer is there on the way back.</summary>
    [Theory, InlineData(860), InlineData(480)]
    public Task A_ChatGPT_sign_in_goes_on_behind_another_section(int width) => Ui(() =>
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var ai = new ChatGptSigninTests.FakeChatGpt();
        var vm = ai.Wire(new SettingsViewModel(new Settings()) { Section = SettingsSection.Ai });
        var w = Open(vm, width);
        vm.IsChatGptProvider = true;
        vm.GptSignInCommand.Execute(null); Pump(); w.UpdateLayout();
        Assert.Contains(Shown<Button>(w), b => b.Content as string == "Open it again");
        Fits(w, "waiting");
        Go(w, SettingsSection.Coach);
        Assert.False(ai.Waiting.IsCancellationRequested);
        Go(w, SettingsSection.Ai);
        Assert.Contains(Shown<Button>(w), b => b.Content as string == "Open it again");
        Go(w, SettingsSection.App);
        ai.Finish(); Pump();
        Assert.Equal(SettingsSection.App, vm.Section); // the answer never moves the player
        Go(w, SettingsSection.Ai);
        Assert.Contains($"Signed in as {vm.GptEmail}.", Words(w));
        Assert.DoesNotContain(Shown<Button>(w), b => b.Content as string == "Open it again");
        Fits(w, "signed in");
        w.Close();
    });

    [Theory, InlineData(860), InlineData(480)]
    public Task A_Copilot_sign_in_goes_on_behind_another_section(int width) => Ui(() =>
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var gh = new CopilotSigninTests.FakeGitHub();
        var vm = new SettingsViewModel(new Settings()) { PendingLabelDelay = TimeSpan.Zero, Section = SettingsSection.Ai, Runtime = new CopilotRuntime { Stage = RuntimeStage.Ready } };
        var w = Open(vm, width);
        gh.Wire(vm);
        vm.IsCopilotProvider = true;
        vm.SignInCommand.Execute(null);
        Go(w, SettingsSection.You);
        gh.GiveCode(); Pump();
        Go(w, SettingsSection.Ai);
        Assert.Contains(Shown<SelectableTextBlock>(w), t => t.Text == "WDJB-MJHT");
        Fits(w, "code");
        Go(w, SettingsSection.RocketLeague);
        gh.Approve(); gh.HasPlan(); Pump();
        Go(w, SettingsSection.Ai);
        Assert.Contains("Signed in as example-player.", Words(w));
        Fits(w, "signed in");
        w.Close();
    });

    /// <summary>The player question, the sound that failed and the update line all change behind another section.</summary>
    [Theory, InlineData(860), InlineData(480)]
    public Task What_changed_behind_another_section_is_there_on_the_way_back(int width) => Ui(() =>
    {
        var main = Home(Saved);
        var sound = new TaskCompletionSource<ChimeResult>();
        var vm = new SettingsViewModel(Saved with { PlayerId = null, PlayerName = null, DetectedPlayerId = null }) { Updates = main, FolderExists = _ => true, Log = _ => { }, PlayReminder = _ => sound.Task };
        vm.SetPlayers([], null, stillLooking: true);
        var w = Open(vm, width);
        Assert.Contains(vm.LookingLine, Words(w));

        Go(w, SettingsSection.RocketLeague);
        vm.HearItCommand.Execute(null);
        Go(w, SettingsSection.App);
        sound.SetResult(ChimeResult.Failed); Pump();
        vm.SetPlayers(Found, null); Pump();
        Assert.Equal((SettingsSection.App, true), (vm.Section, vm.YouTab.Waits));

        Go(w, SettingsSection.RocketLeague);
        Assert.Contains(Words(w), t => t is not null && t.StartsWith("The sound didn't play."));
        Fits(w, "sound");
        main.NewVersion = "0.6.0"; main.Update = UpdateStage.Downloading; main.UpdateProgress = 42;
        Go(w, SettingsSection.App);
        Assert.Equal(42, Shown<ProgressBar>(w).Single().Value);
        Fits(w, "downloading");
        Go(w, SettingsSection.You);
        Assert.Contains("Which one is you?", Words(w));
        Assert.Equal(2, Shown<RadioButton>(w).Count(r => r.Classes.Contains("player")));
        Fits(w, "question");
        vm.ChooseCommand.Execute(vm.Players[1]); Pump(); w.UpdateLayout();
        Assert.Contains("nightowl_rl", Words(w));
        Assert.False(vm.YouTab.Waits);
        w.Close();
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task Show_me_is_there_only_when_it_was_on(bool on) => Ui(() =>
    {
        var vm = new SettingsViewModel(Saved with { ShowMe = on }) { Section = SettingsSection.RocketLeague };
        var w = Open(vm);
        Assert.Equal(on, Words(w).Contains("Show me"));
        Assert.Equal(on, Shown<ToggleSwitch>(w).Any(t => AutomationProperties.GetName(t) == "Let Show me open goals in Rocket League"));
        w.Close();
    });
}
