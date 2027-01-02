using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Settings in sections (#126): what is where, how the window opens, the keyboard, and a Save that is refused.</summary>
[Collection(HeadlessUi.Name)]
public class SettingsSectionsTests
{
    static readonly Settings Saved = new()
    {
        ReplayFolderOverride = ScreenshotTests.FakeReplayFolder, PlayerId = "epic:k", PlayerName = "Kestrel", SaveReminder = true, SaveReminderAsked = true,
        AiBaseUrl = "https://api.openai.com/v1", AiModel = "gpt-6-luna", AiKeyProtected = "x", ShowMe = true,
    };
    static readonly Settings Custom = Saved with { AiBaseUrl = "https://openrouter.ai/api/v1", AiModel = "anthropic/claude-sonnet-5.5" };
    static readonly PlayerIdentity.Candidate[] Found = [new("epic:k", "Kestrel", "Epic", 14, 15), new("76561198000000002", "nightowl_rl", "Steam", 11, 15)];
    static readonly SettingsSection[] All = Enum.GetValues<SettingsSection>();

    static MainViewModel Home(Settings s) => new(s) { AppVersion = "0.5.1", CheckUpdate = _ => Task.FromResult<string?>(null), StatsApi = StatsApiStage.Connected };

    static SettingsViewModel Vm(Settings? settings = null, MainViewModel? main = null)
    {
        var s = settings ?? Saved;
        var vm = new SettingsViewModel(s) { Updates = main ?? Home(s), FolderExists = _ => true };
        vm.SetPlayers(Found, "epic:k");
        return vm;
    }

    static Task Ui(Action act) => ScreenshotTests.Session.Dispatch(act, CancellationToken.None);
    static void Pump() { for (var i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }
    static void Settle(Window w)
    {
        for (var i = 0; i < 15; i++) { Pump(); Thread.Sleep(10); } // the SVGs load on a pool thread
        w.UpdateLayout();
    }

    static SettingsWindow Open(SettingsViewModel vm, double width = 860, double height = 720)
    {
        var w = (SettingsWindow)ScreenshotTests.Open(() => new SettingsWindow { DataContext = vm }, width, height, false, $"{vm.Section} {width}x{height}");
        Pump();
        return w;
    }

    static string? Focused(Window w) => w.FocusManager?.GetFocusedElement() is Control c ? AutomationProperties.GetName(c) ?? (c as ContentControl)?.Content as string : null;
    static List<TabItem> Rows(Window w) => [.. w.GetVisualDescendants().OfType<TabItem>()];
    static List<T> Shown<T>(Window w) where T : Control => [.. w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible)];
    static void Press(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { w.KeyPressQwerty(k, m); w.KeyReleaseQwerty(k, m); Pump(); }
    static void Shot(Window w, string name) { Settle(w); ScreenshotTests.Keep(w, $"sections-{name}"); }

    [Fact]
    public Task Every_section_shows_its_own_settings_under_its_title() => Ui(() =>
    {
        var vm = Vm();
        var w = Open(vm);
        var seen = new Dictionary<SettingsSection, string[]>();
        foreach (var s in All)
        {
            vm.Section = s;
            Settle(w);
            var title = Assert.Single(Shown<TextBlock>(w), t => AutomationProperties.GetHeadingLevel(t) == 1);
            Assert.Equal(((SettingsTab[])[vm.YouTab, vm.RocketLeagueTab, vm.CoachTab, vm.AiTab, vm.AppearanceTab, vm.AppTab])[(int)s].Title, title.Text);
            Assert.Contains("John Debrief is listening.", Shown<TextBlock>(w).Select(t => t.Text)); // with every section
            seen[s] =
            [
                .. Shown<Control>(w).Where(c => c is TextBox or ToggleSwitch or RadioButton or Slider or Button and not ToggleButton and not RepeatButton && c.TemplatedParent is null)
                    .Select(c => AutomationProperties.GetName(c) is { Length: > 0 } name ? name : (c as ContentControl)?.Content as string ?? "").Except(["Cancel", "Save"]),
            ];
        }
        w.Close();
        Assert.Equal(["That's not me", "Not set", "he/him", "she/her", "they/them", "Replay folder", "Browse…", "Use default"], seen[SettingsSection.You]);
        Assert.Equal(["Remind me to save the replay", "Play a sound with the reminder", "Reminder volume", "Hear the reminder sound", "Let Show me open goals in Rocket League"], seen[SettingsSection.RocketLeague]);
        Assert.Equal(["John", "Marzipan", "Jason", "Vanessa", "Yuki", "Tm8", "Coach's name"], seen[SettingsSection.Coach]);
        Assert.Equal(["ChatGPT", "GitHub Copilot", "OpenAI", "Anthropic", "Gemini", "Custom", "Get an OpenAI key", "API key", "Forget key", "Model"], seen[SettingsSection.Ai]);
        Assert.Equal(["Chat and dashboard side by side"], seen[SettingsSection.Appearance]);
        Assert.Equal(["Start with Windows, in the tray", "Check for updates", "What's new", "Report a problem"], seen[SettingsSection.App]);
    });

    [Fact]
    public Task Nothing_is_cut_off_at_any_size() => Ui(() =>
    {
        foreach (var (width, height) in new[] { (860.0, 720.0), (640.0, 480.0), (480.0, 480.0) })
            foreach (var s in All)
            {
                var vm = Vm();
                vm.Section = s;
                var w = Open(vm, width, height);
                Assert.Equal(width < 640, w.FindControl<TabControl>("Sections")!.Classes.Contains("narrow"));
                Assert.All(Rows(w), r => Assert.True(r.TranslatePoint(new(r.Bounds.Width, 0), w)!.Value.X <= width, $"{r.Header} at {width}"));
                Assert.Equal(width >= 640, Shown<CouchDebrief.App.John.JohnView>(w).Any(x => x.Name == "Mechanic"));
                Shot(w, $"{(int)s + 1:00}-{s.ToString().ToLowerInvariant()}-{width}x{height}");
                w.Close();
            }
    });

    [Fact]
    public Task The_list_is_six_named_tabs_with_their_own_icons() => Ui(() =>
    {
        var vm = Vm();
        var w = Open(vm);
        var rows = Rows(w);
        Assert.Equal(["You and replays", "Rocket League", "Your coach", "AI connection", "Appearance", "App"], rows.Select(AutomationProperties.GetName));
        Assert.All(rows, r => Assert.Equal(AutomationControlType.TabItem, ControlAutomationPeer.CreatePeerForElement(r).GetAutomationControlType()));
        var icons = rows.Select(r => r.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "icon")).ToList();
        Assert.All(icons, i => Assert.True(i.IsEffectivelyVisible && i.Data is not null));
        Assert.Equal(6, icons.Select(i => i.Data!.Bounds).Distinct().Count());
        w.Close();
    });

    [Fact]
    public Task Opened_for_a_reason_it_starts_there() => Ui(() =>
    {
        var vm = Vm(new Settings { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder });
        Assert.Equal(SettingsSection.You, vm.Section);
        var w = Open(vm);
        w.Show(SettingsSection.Ai); Pump();
        Assert.Equal((SettingsSection.Ai, "ChatGPT"), (vm.Section, Focused(w))); // nothing picked yet: the first choice
        w.Show(SettingsSection.App); Pump();
        Assert.Equal((SettingsSection.App, "App"), (vm.Section, Focused(w)));
        vm.IsGemini = true;
        w.Show(SettingsSection.Ai); Pump();
        Assert.Equal("Gemini", Focused(w));
        w.Close();
    });

    [Fact]
    public Task The_keyboard_goes_through_the_sections() => Ui(() =>
    {
        var vm = Vm();
        var saved = false;
        vm.Saved += _ => saved = true;
        foreach (var width in new[] { 860, 480 })
        {
            vm.Section = SettingsSection.You;
            var w = Open(vm, width);
            Rows(w)[0].Focus(NavigationMethod.Tab); Pump();
            Press(w, width == 860 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowRight);
            Assert.Equal((SettingsSection.RocketLeague, "Rocket League"), (vm.Section, Focused(w)));
            Press(w, PhysicalKey.Tab); // one Tab stop: the next one is in the section
            Assert.Equal((width, "Remind me to save the replay"), (width, Focused(w)));
            Press(w, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Equal("Rocket League", Focused(w));
            Press(w, width == 860 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowRight);
            Press(w, PhysicalKey.Enter);
            Assert.Equal("John", Focused(w));
            Assert.False(saved); // Enter on the list goes in, it never saves
            Press(w, PhysicalKey.Tab, RawInputModifiers.Control);
            Assert.Equal((SettingsSection.Ai, "AI connection"), (vm.Section, Focused(w)));
            Press(w, PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Equal(SettingsSection.Coach, vm.Section);
            for (var i = 0; i < 4; i++) Press(w, PhysicalKey.Tab, RawInputModifiers.Control);
            Assert.Equal(SettingsSection.You, vm.Section); // round the end
            w.Close();
        }
        var field = Open(vm);
        Shown<TextBox>(field)[0].Focus(NavigationMethod.Tab);
        Press(field, PhysicalKey.Enter); // in a field it still saves
        Assert.True(saved);
        field.Close();
    });

    [Fact]
    public Task Edits_stay_while_the_section_changes_and_Save_writes_them_all() => Ui(() =>
    {
        var vm = Vm();
        Settings? saved = null;
        vm.Saved += s => saved = s;
        var w = Open(vm);
        void Go(SettingsSection s) { vm.Section = s; Pump(); w.UpdateLayout(); }
        Shown<TextBox>(w).Single().Text = @"E:\Demos";
        Go(SettingsSection.RocketLeague);
        Shown<Slider>(w).Single().Value = 35;
        Go(SettingsSection.Coach);
        Shown<TextBox>(w).Single().Text = "Agnes";
        Shown<RadioButton>(w).Single(r => AutomationProperties.GetName(r) == "Tm8").IsChecked = true;
        Go(SettingsSection.Ai);
        Shown<TextBox>(w).Single(t => AutomationProperties.GetName(t) == "Model").Text = "gpt-6.1-terra";
        Go(SettingsSection.Appearance);
        Shown<ToggleSwitch>(w).Single().IsChecked = false;
        Go(SettingsSection.App);
        Shown<ToggleSwitch>(w).Single().IsChecked = false;
        foreach (var s in All) Go(s);
        vm.SaveCommand.Execute(null);
        w.Close();
        Assert.Equal(Saved with
        {
            ReplayFolderOverride = @"E:\Demos", ReminderVolume = 35, CoachFirstName = "Agnes", Coach = CoachId.Tm8, AiModel = "gpt-6.1-terra", StartWithWindows = false, OneColumn = true,
            DetectedPlayerId = "epic:k",
        }, saved);
    });

    /// <summary>Every value differs from its default, so one that a section drops or resets on a visit shows up here.</summary>
    [Theory, InlineData("key"), InlineData("copilot"), InlineData("chatgpt")]
    public Task A_full_settings_file_comes_out_of_every_section_as_it_was(string ai) => Ui(() =>
    {
        var before = new Settings
        {
            CoachFirstName = "Agnes", ReplayFolderOverride = @"E:\Demos", StartWithWindows = false, StartupAsked = true, TrayHintShown = true,
            PlayerId = "76561198000000002", PlayerName = "nightowl_rl", PlayerPicked = true, DetectedPlayerId = "epic:k",
            AiBaseUrl = "http://localhost:11434/v1", AiModel = "qwen3", AiKeyProtected = "key",
            UseCopilot = ai == "copilot", CopilotTokenProtected = "copilot", CopilotLogin = "example-player", CopilotDownloadDeclined = true,
            UseChatGpt = ai == "chatgpt", ChatGptTokenProtected = "chatgpt", ChatGptEmail = "mika@example.com", ChatGptPlanUsage = true,
            Coach = CoachId.Tm8, PlayerPronouns = PlayerPronouns.They, OneColumn = true,
            SaveReminder = true, ReminderSound = false, ReminderVolume = 37, SaveReminderAsked = true, ShowMe = true, StatsApiPreviousRate = "0",
        };
        var untouched = new Settings();
        Assert.All(typeof(Settings).GetProperties().Where(p => p.CanWrite && p.Name is not ("Unread" or "UseCopilot" or "UseChatGpt" or "StartupAsked")),
            p => Assert.False(Equals(p.GetValue(before), p.GetValue(untouched)), $"{p.Name} is new: give it a value here"));

        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "settings.json");
            Assert.True(before.Save(file));
            var main = Home(Settings.Load(file));
            main.Runtime.Stage = RuntimeStage.Ready;
            var vm = new SettingsViewModel(main.Settings, () => main.Settings) { Updates = main, Runtime = main.Runtime, FolderExists = _ => true };
            vm.SetPlayers(Found, main.Settings.Detected);
            Settings? saved = null;
            vm.Saved += s => saved = s;
            var w = Open(vm);
            foreach (var s in All.Concat(All.Reverse())) { vm.Section = s; Settle(w); }
            vm.SaveCommand.Execute(null);
            w.Close();
            Assert.Null(vm.Error);
            Assert.True(saved!.Save(file));
            Assert.Equal(before, Settings.Load(file));
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task A_bad_endpoint_opens_the_section_with_the_field() => Ui(() =>
    {
        var vm = Vm(Custom);
        Settings? saved = null;
        vm.Saved += s => saved = s;
        var w = Open(vm);
        vm.AiBaseUrl = "openrouter.ai/api";
        vm.Section = SettingsSection.Coach; Pump();
        vm.Coach = CoachId.Tm8;
        vm.SaveCommand.Execute(null); Pump();
        Assert.Null(saved);
        Assert.Equal((SettingsSection.Ai, "Endpoint", true), (vm.Section, Focused(w), vm.AiTab.Waits));
        Assert.Equal("AI connection, needs a look", AutomationProperties.GetName(Rows(w)[3]));
        Shot(w, "error-endpoint");
        // The message and the mark stay while the player looks around, also after a change that has nothing to do with it.
        vm.Section = SettingsSection.RocketLeague; Pump();
        vm.SaveReminder = false;
        Assert.True(vm.AiTab.Waits);
        var line = Assert.Single(Shown<TextBlock>(w), t => t.Text == vm.Error);
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(line));
        vm.SaveReminder = true;
        vm.AiBaseUrl = "https://openrouter.ai/api/v1"; // the cause is gone
        Assert.Equal((null, false), (vm.Error, vm.AiTab.Waits));
        vm.SaveCommand.Execute(null);
        Assert.Equal((CoachId.Tm8, "https://openrouter.ai/api/v1"), (saved!.Coach, saved.AiBaseUrl));
        w.Close();
    });

    [Fact]
    public Task A_missing_key_or_sign_in_gets_the_focus() => Ui(() =>
    {
        foreach (var (pick, focus) in new (Action<SettingsViewModel>, string)[]
                 { (vm => vm.IsGemini = true, "API key"), (vm => vm.IsChatGptProvider = true, "Continue with ChatGPT"), (vm => vm.IsCustom = true, "API key") })
        {
            var vm = Vm();
            pick(vm);
            var w = Open(vm);
            vm.SaveCommand.Execute(null); Pump();
            Assert.Equal((SettingsSection.Ai, focus, true), (vm.Section, Focused(w), vm.AiTab.Waits));
            w.Close();
        }
        // While Copilot downloads, the way to stop it is not the way on.
        var busy = new CopilotRuntime { Stage = RuntimeStage.Downloading };
        var waits = new SettingsViewModel(Saved) { Runtime = busy, IsCopilotProvider = true };
        var window = Open(waits);
        waits.SaveCommand.Execute(null); Pump();
        Assert.Equal("GitHub Copilot", Focused(window));
        window.Close();
    });

    [Fact]
    public void Forgetting_the_key_that_blocked_Save_clears_the_error()
    {
        var vm = new SettingsViewModel(Saved) { IsGemini = true };
        vm.SaveCommand.Execute(null);
        Assert.True(vm.AiTab.Waits);
        vm.ForgetKeyCommand.Execute(null);
        Assert.Equal((null, false), (vm.Error, vm.AiTab.Waits));
    }

    [Fact]
    public Task A_game_file_that_cannot_be_changed_opens_the_switch() => Ui(() =>
    {
        var off = Saved with { SaveReminder = false, ShowMe = false };
        foreach (var (was, change, result, section, focus) in new (Settings, Action<SettingsViewModel>, StatsApiSetupResult, SettingsSection, string?)[]
                 {
                     (off, vm => vm.SaveReminder = true, StatsApiSetupResult.Locked, SettingsSection.RocketLeague, "Remind me to save the replay"),
                     (off with { ShowMe = true }, vm => vm.ShowMe = false, StatsApiSetupResult.Locked, SettingsSection.RocketLeague, "Let Show me open goals in Rocket League"),
                     (off, vm => vm.SaveReminder = true, StatsApiSetupResult.NotSaved, SettingsSection.Coach, null), // nothing in a section puts that right
                     (off, vm => vm.ReplayFolder = @"E:\Demos", StatsApiSetupResult.NoFolder, SettingsSection.Coach, null),
                 })
        {
            var vm = Vm(was, new MainViewModel(was) { ApplySettings = _ => (result, was) });
            var saved = false;
            vm.Saved += _ => saved = true;
            var w = Open(vm);
            change(vm);
            vm.Section = SettingsSection.Coach; Pump();
            vm.SaveCommand.Execute(null); Pump();
            Assert.False(saved);
            Assert.NotNull(vm.Error);
            Assert.Equal((section, focus, section == SettingsSection.RocketLeague), (vm.Section, Focused(w), vm.RocketLeagueTab.Waits));
            w.Close();
        }
    });

    [Fact]
    public void A_section_is_marked_while_something_in_it_waits()
    {
        var vm = new SettingsViewModel(Saved) { FolderExists = f => f != @"E:\Gone" };
        bool[] Marks() => [vm.YouTab.Waits, vm.RocketLeagueTab.Waits, vm.CoachTab.Waits, vm.AiTab.Waits, vm.AppTab.Waits];
        Assert.DoesNotContain(true, Marks());
        vm.ReplayFolder = @"E:\Gone";
        Assert.Equal([true, false, false, false, false], Marks());
        vm.ResetReplayFolderCommand.Execute(null);
        Assert.DoesNotContain(true, Marks());

        var unsure = new SettingsViewModel(new Settings()) { FolderExists = _ => true };
        unsure.SetPlayers(Found, null);
        Assert.Equal("You and replays, needs a look", unsure.YouTab.AccessibleName);
        unsure.ChooseCommand.Execute(unsure.Players[0]);
        Assert.Equal("You and replays", unsure.YouTab.AccessibleName);

        var silent = Home(Saved);
        silent.StatsApi = StatsApiStage.NoAnswer;
        var asked = new SettingsViewModel(Saved) { Updates = silent }; // no answer before the window opened
        Assert.True(asked.RocketLeagueTab.Waits);
        silent.StatsApi = StatsApiStage.Connected;
        Assert.False(asked.RocketLeagueTab.Waits);
    }

    /// <summary>Regression: the endpoint field is hidden with a plan picked, but a broken address in it still refused the Save.</summary>
    [Theory, InlineData("ChatGPT"), InlineData("Copilot"), InlineData("OpenAI")]
    public void A_bad_endpoint_left_behind_does_not_block_Save(string then)
    {
        var start = Custom with { UseCopilot = false, CopilotTokenProtected = "x", CopilotLogin = "example-player", ChatGptTokenProtected = "x", ChatGptEmail = "mika@example.com", ChatGptPlanUsage = true };
        if (then == "OpenAI") start = start with { AiKeyProtected = null };
        var vm = new SettingsViewModel(start) { FolderExists = _ => true };
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.IsCustom = true;
        vm.AiBaseUrl = "openrouter.ai/api"; vm.AiModel = "typed-for-it";
        if (then != "OpenAI") vm.NewApiKey = "sk-typed-for-it";
        vm.IsChatGptProvider = then == "ChatGPT"; vm.IsCopilotProvider = then == "Copilot"; vm.IsOpenAi = then == "OpenAI";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Error);
        Assert.Equal((then == "ChatGPT", then == "Copilot"), (saved!.UseChatGpt, saved.UseCopilot));
        // The endpoint, its model and its key belong together: all three stay as saved.
        Assert.Equal(then == "OpenAI" ? ("https://api.openai.com/v1", "gpt-6-luna", null) : (start.AiBaseUrl, start.AiModel, start.AiKeyProtected), (saved.AiBaseUrl, saved.AiModel, saved.AiKeyProtected));
    }

    static CouchDebrief.App.App AppWith(MainViewModel vm) => new() { _vm = vm };

    /// <summary>Regression: with a refused key or sign-in, "Check it in Settings" and "Sign in again" opened Settings at the top.</summary>
    [Theory, InlineData("take"), InlineData("summary"), InlineData("question"), InlineData("nothing")]
    public Task A_refused_key_opens_the_AI_connection(string where) => Ui(() =>
    {
        var vm = new MainViewModel(AskFixture.WithKey with { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder, PlayerId = "k", PlayerName = AskFixture.Name })
        {
            Clock = () => AskFixture.Now, GameStartedAt = () => AskFixture.Now.AddMinutes(-49), GameRunning = true, Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(AskFixture.Tonight[0]),
            AskCoach = (_, _, _) => where == "take" ? throw new CoachTakeException(TakeState.BadKey) : Task.FromResult("Nice."),
            AskSession = (_, _, _) => where == "summary" ? throw new CoachTakeException(TakeState.BadKey) : Task.FromResult("Nice."),
        };
        var saving = vm.OnReplaySaved("0");
        while (!saving.IsCompleted) Pump();
        vm.GameRunning = false;
        Pump();
        if (where == "question") vm.Turns.Add(new AskTurn("Who?", AskFixture.Now) { State = TakeState.BadKey });
        Assert.Equal((where == "take", where == "summary", where == "question"), (vm.Latest!.TakeState == TakeState.BadKey, vm.SummaryState == TakeState.BadKey, vm.Turn?.State == TakeState.BadKey));
        Assert.False(vm.NeedsKey);

        var app = AppWith(vm);
        app.OpenSettings(); Pump();
        var settings = (SettingsViewModel)app._settingsWindow!.DataContext!;
        Assert.Equal(where == "nothing" ? SettingsSection.You : SettingsSection.Ai, settings.Section);
        app._settingsWindow.Close();
    });

    [Fact]
    public Task Each_way_into_Settings_opens_its_section() => Ui(() =>
    {
        var app = AppWith(new MainViewModel(new Settings { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder }));
        SettingsViewModel Now() { Pump(); return (SettingsViewModel)app._settingsWindow!.DataContext!; }

        app.OpenSettings(); // "Set up the coach": no AI yet
        var first = Now();
        Assert.Equal((SettingsSection.Ai, "ChatGPT"), (first.Section, Focused(app._settingsWindow!)));
        // Already open: the same window goes there, and a plain "Settings" leaves it where it is.
        app.OnCheckUpdatesClicked(null, EventArgs.Empty);
        Assert.Same(first, Now());
        Assert.Equal((SettingsSection.App, "App"), (first.Section, Focused(app._settingsWindow!)));
        app.OnSettingsClicked(null, EventArgs.Empty);
        Assert.Equal(SettingsSection.App, Now().Section);
        app.OpenSettingsOnKey();
        Assert.Equal((SettingsSection.Ai, true), (Now().Section, first.IsOpenAi));
        app._settingsWindow!.Close();
        Assert.Null(app._settingsWindow);

        app.OnSettingsClicked(null, EventArgs.Empty); // the last section is not remembered
        Assert.Equal(SettingsSection.You, Now().Section);
        app._settingsWindow!.Close();
    });

    /// <summary>Another coach, name and pronouns picked, then Cancel: nothing is saved and the coach on the couch stays.</summary>
    [Fact]
    public Task Cancel_in_the_app_saves_nothing_and_keeps_the_coach() => Ui(() =>
    {
        var before = new Settings { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder, PlayerId = "k", PlayerName = "Kestrel", Coach = CoachId.Yuki, CoachFirstName = "Agnes" };
        var saves = 0;
        var app = AppWith(new MainViewModel(before) { ApplySettings = s => { saves++; return (StatsApiSetupResult.Ok, s); } });
        app.OnSettingsClicked(null, EventArgs.Empty); Pump();
        var settings = (SettingsViewModel)app._settingsWindow!.DataContext!;
        (settings.Coach, settings.CoachFirstName, settings.PlayerPronouns) = (CoachId.Tm8, "Bob", PlayerPronouns.They);
        settings.CancelCommand.Execute(null); Pump();
        Assert.Null(app._settingsWindow);
        Assert.Equal(0, saves);
        Assert.Same(before, app._vm!.Settings);
    });

    /// <summary>Regression: the smallest size grew with the text without a limit, so at 225% Save was under the taskbar of a 1080p screen.</summary>
    [Fact]
    public Task Big_text_keeps_the_smallest_window_on_the_screen() => Ui(() =>
    {
        foreach (var scale in new[] { 1.5, 2.25 })
        {
            var vm = Vm();
            var w = new SettingsWindow { DataContext = vm };
            CouchDebrief.App.Accessibility.ScaleText(w, scale);
            Assert.True(w.MinWidth <= 1600 && w.MinHeight <= 1000, $"{scale}: at least {w.MinWidth}x{w.MinHeight}");
            w.Show(); Settle(w);
            Assert.DoesNotContain("narrow", w.FindControl<TabControl>("Sections")!.Classes); // the list stays at the default size
            Shot(w, $"text-{scale * 100:0}-default");
            w.Width = w.MinWidth; w.Height = w.MinHeight;
            foreach (var s in All)
            {
                vm.Section = s;
                Settle(w);
                var save = Shown<Button>(w).Single(b => b.Content as string == "Save");
                var corner = save.TranslatePoint(new(save.Bounds.Width, save.Bounds.Height), w)!.Value;
                Assert.True(corner.X <= w.Bounds.Width && corner.Y <= w.Bounds.Height, $"{scale}: Save ends at {corner}");
                Assert.All(Rows(w), r => Assert.True(r.TranslatePoint(new(r.Bounds.Width, 0), w)!.Value.X <= w.Bounds.Width, $"{scale}: {r.Header}"));
            }
            Shot(w, $"text-{scale * 100:0}-smallest");
            w.Close();
        }
        // The main window keeps the size it had; only its smallest size has the limit.
        var main = new MainWindow { DataContext = new MainViewModel(new Settings()) };
        CouchDebrief.App.Accessibility.ScaleText(main, 1.5);
        Assert.Equal((1440, 1000, 1080, 780), (main.Width, main.Height, main.MinWidth, main.MinHeight));
    });

    /// <summary>Whether the control draws the 2 px Paper ring, and whether the theme draws its own around it.</summary>
    static (bool Own, bool Theme) Rings(Control c) =>
        (c.GetVisualDescendants().OfType<Border>().Any(b => b.BorderThickness == new Thickness(2) && b.BorderBrush == Application.Current!.FindResource("PaperBrush")),
         AdornerLayer.GetAdornerLayer(c)!.Children.Any(a => AdornerLayer.GetAdornedElement(a) == c));

    /// <summary>The same regression in the main window: the choices for a goal, and the button that sends a question.</summary>
    [Theory, InlineData("goal"), InlineData("send")]
    public Task A_focused_control_in_the_main_window_shows_one_ring(string which) => Ui(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = which == "goal" ? GoalFixture.Vm(GoalFixture.Before(), () => GoalFixture.Now) : AskFixture.Vm(pump: Pump);
            if (which == "goal") { vm.DashboardOpen = true; vm.ChooseGoalCommand.Execute(null); }
            else vm.Question = "Who?"; // the button is off without a question
            var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
            w.Show(); w.Activate(); Settle(w);
            var controls = Shown<Button>(w).Where(b => b.Classes.Contains(which)).ToList();
            Assert.NotEmpty(controls);
            List<(bool, bool)> rings = [];
            foreach (var c in controls)
            {
                Assert.True(c.Focus(NavigationMethod.Tab)); Pump(); w.UpdateLayout();
                rings.Add(Rings(c));
            }
            Shot(w, $"focus-{which}");
            w.Close();
            Assert.All(rings, r => Assert.Equal((true, false), r));
        }
        finally { MainWindow.Motion = true; }
    });

    /// <summary>Regression: controls that draw their own Paper ring also got the theme's.</summary>
    [Fact]
    public Task A_focused_control_shows_one_ring() => Ui(() =>
    {
        var vm = Vm();
        vm.NotMeCommand.Execute(null);
        var w = Open(vm);
        List<string> doubled = [], seen = [];
        foreach (var s in All)
        {
            vm.Section = s; Settle(w);
            if (s == SettingsSection.You) Check(Shown<RadioButton>(w));
            vm.ClosePickerCommand.Execute(null); Settle(w);
            Check(Shown<Control>(w).Where(c => c is RadioButton or TabItem || c is Button b && b.Classes.Contains("quiet")));
        }
        void Check(IEnumerable<Control> controls)
        {
            foreach (var c in controls.ToList())
            {
                Assert.True(c.Focus(NavigationMethod.Tab)); Pump(); w.UpdateLayout();
                var (own, theme) = Rings(c);
                var name = $"{c.GetType().Name}.{string.Join('.', c.Classes.Where(k => k[0] != ':'))}";
                seen.Add(name);
                Assert.True(own, $"{name} draws no ring");
                if (theme) doubled.Add(name);
            }
        }
        vm.Section = SettingsSection.Ai; Pump();
        Shown<RadioButton>(w)[0].Focus(NavigationMethod.Tab);
        Shot(w, "focus-pill");
        w.Close();
        Assert.Equal(["Button.quiet", "RadioButton.coach", "RadioButton.persona.player", "RadioButton.segment", "RadioButton.segment.pronoun"], seen.Where(n => !n.StartsWith("TabItem")).Distinct().Order());
        Assert.Empty(doubled.Distinct());
    });

    [Fact]
    public Task Nothing_in_the_window_fades() => Ui(() =>
    {
        var w = Open(Vm());
        foreach (var style in w.Styles.OfType<Avalonia.Styling.Style>()) Assert.Empty(style.Animations);
        w.Close();
    });

    [Fact]
    public Task High_contrast_marks_the_picked_row() => Ui(() =>
    {
        (string Key, Color Color)[] high = [("RoomBrush", Colors.Black), ("CushionBrush", Colors.Black), ("SeamBrush", Colors.White), ("ShellBrush", Colors.Yellow),
            ("MarigoldBrush", Colors.Yellow), ("PaperBrush", Colors.White), ("MutedTextBrush", Colors.White), ("PlayerBrush", Colors.Black), ("InkBrush", Colors.Black)];
        SolidColorBrush Brush(string key) => (SolidColorBrush)Application.Current!.FindResource(key)!;
        var before = high.Select(h => Brush(h.Key).Color).ToArray();
        try
        {
            foreach (var h in high) Brush(h.Key).Color = h.Color;
            var vm = Vm();
            vm.Section = SettingsSection.RocketLeague;
            var w = Open(vm);
            var row = Rows(w)[1].GetVisualDescendants().OfType<Border>().Single(b => b.Name == "row");
            Assert.Equal((Colors.Black, Colors.White), (((ISolidColorBrush)row.Background!).Color, ((ISolidColorBrush)row.BorderBrush!).Color));
            Shot(w, "high-contrast");
            w.Close();
        }
        finally { for (var i = 0; i < high.Length; i++) Brush(high[i].Key).Color = before[i]; }
    });
}
