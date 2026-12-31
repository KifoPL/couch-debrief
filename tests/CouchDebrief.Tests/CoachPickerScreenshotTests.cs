using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>"Your coach" and "Your pronouns" in Settings, and the picked coach everywhere it shows.</summary>
public partial class ScreenshotTests
{
    static List<RadioButton> CoachTiles(Window w) => [.. w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("coach"))];
    static List<RadioButton> Pronouns(Window w) => [.. w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("pronoun"))];
    static JohnView Art(Control c) => c.GetVisualDescendants().OfType<JohnView>().Single();
    static JohnView Portrait(Window w) => w.GetVisualDescendants().OfType<JohnView>().Single(j => j.Name == "Mechanic");
    static Rect In(Control c, Window w) => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(w)!.Value);

    static SettingsWindow CoachSettings(SettingsViewModel vm, double width, double height, double text = 1)
    {
        var w = new SettingsWindow { DataContext = vm, Width = width, Height = height };
        Accessibility.ScaleText(w, text);
        w.Show();
        w.Activate(); // the coaches move only in front
        for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
        return w;
    }

    [Theory]
    [InlineData(CoachId.John, "", 860, 720, 1)]
    [InlineData(CoachId.John, "", 480, 720, 1)]
    [InlineData(CoachId.John, "", 640, 480, 1)]
    [InlineData(CoachId.Vanessa, "", 860, 720, 1)]
    [InlineData(CoachId.Vanessa, "", 480, 720, 1)]
    [InlineData(CoachId.Vanessa, "", 640, 480, 1)]
    [InlineData(CoachId.Vanessa, "Wilhelmina-Wwwwwwwwwwwww", 860, 720, 1)] // 24 wide letters
    [InlineData(CoachId.Yuki, "Wilhelmina-Wwwwwwwwwwwww", 480, 720, 1)]
    [InlineData(CoachId.Jason, "", 860, 667, 1.5)]
    [InlineData(CoachId.Yuki, "", 480, 480, 1.5)]
    public Task Settings_coach_tiles_render(CoachId coach, string name, double width, double height, double text) => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder, Coach = coach, CoachFirstName = name }) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, width, height, text);
        var what = $"{coach}{(name == "" ? "" : "-renamed")}-{width}x{height}{(text > 1 ? "-text150" : "")}".ToLowerInvariant();

        var tiles = CoachTiles(w);
        Assert.Equal(6, tiles.Count);
        var at = tiles.Select(t => In(t, w)).ToList();
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(at[i % 3].X, at[i].X, 1.0); // always three in a row
            Assert.Equal(at[i / 3 * 3].Y, at[i].Y, 1.0);
            Assert.Equal(at[0].Size.Width, at[i].Width, 1.0);
            Assert.Equal(at[0].Size.Height, at[i].Height, 1.0);
            Assert.True(at[i].Right <= w.Bounds.Width - 20, $"{what}: tile {i} ends at {at[i].Right}");
        }
        Assert.True(at[1].X > at[0].Right && at[3].Y > at[0].Bottom);
        // a third of the width is rarely a whole pixel: the last tile must still end with its column, or its edge is cut off
        var column = In(w.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "CoachGrid"), w);
        Assert.InRange(at[2].Right, column.Right - 2.01 * text, column.Right + .01);
        var field = In(w.GetVisualDescendants().OfType<TextBox>().Single(b => AutomationProperties.GetName(b) == "Coach's name" && b.IsEffectivelyVisible), w);
        Assert.Equal(column.X, field.X, .5); // under its label, not in the middle
        Assert.Equal(Math.Min(280 * text, column.Width), field.Width, 1.01 * text); // a whole pixel of rounding
        Assert.All(tiles, t => Assert.Equal(width >= 760 ? 124 : 84, Art(t).Bounds.Height));
        foreach (var t in w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
        {
            Assert.True(In(t, w).Right <= w.Bounds.Width + .5, $"{what}: \"{t.Text}\" leaves the window");
            Assert.True(t.Bounds.Height >= t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - .5, $"{what}: \"{t.Text}\" clipped");
        }
        Assert.All(w.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.TemplatedParent is null),
            s => Assert.True(s.Extent.Width <= s.Viewport.Width + .5, $"{what}: scrolls sideways"));

        // the picked tile: filled, a 2 px coral edge and the dot; no dot anywhere else
        Assert.Equal(coach, (CoachId)tiles.FindIndex(t => t.IsChecked == true));
        foreach (var t in tiles)
        {
            var card = t.GetVisualDescendants().OfType<Border>().First(b => b.Name == "card");
            var dot = t.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single(e => e.Name == "mark");
            var picked = t.IsChecked == true;
            Assert.Equal(picked, dot.IsVisible);
            Assert.Equal(picked ? 2 : 1, card.BorderThickness.Left);
            Assert.Same(w.FindResource(picked ? "PlayerBrush" : "CushionBrush"), card.Background);
            Assert.Same(w.FindResource(picked ? "ShellBrush" : "SeamBrush"), card.BorderBrush);
            if (picked) Assert.Equal(width >= 760 ? 14 : 10, dot.Bounds.Width);
        }
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible), t => t.Text == "Your pronouns");
        foreach (var j in w.GetVisualDescendants().OfType<JohnView>()) j.Advance(0);
        Keep(w, $"settings-coach-{what}");
        w.Close();
    }, CancellationToken.None);

    /// <summary>The player's own pronouns stand with the player, between "You" and the replay folder, not with the coach.</summary>
    [Theory]
    [InlineData(860)]
    [InlineData(480)]
    public Task Your_pronouns_are_in_You_and_replays(double width) => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder, PlayerId = "epic:k", PlayerName = "Kestrel", PlayerPronouns = PlayerPronouns.She }) { Section = SettingsSection.You };
        vm.SetPlayers([new("epic:k", "Kestrel", "Epic", 14, 15)], "epic:k");
        var w = Open(() => new SettingsWindow { DataContext = vm }, width, 720, false, $"pronouns {width}");
        var pills = Pronouns(w);
        Assert.Equal(["Not set", "he/him", "she/her", "they/them"], pills.Select(p => p.Content as string));
        Assert.Equal("she/her", Assert.Single(pills, p => p.IsChecked == true).Content);
        Assert.Equal("Your pronouns", AutomationProperties.GetName((Control)pills[0].GetVisualParent()!));
        Assert.Single(pills.Select(p => p.GroupName).Distinct());
        double Top(string label) => In(w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Classes.Contains("label") && t.Text == label), w).Y;
        Assert.True(Top("You") < Top("Your pronouns") && Top("Your pronouns") < Top("Replay folder"));
        Assert.All(pills, p => Assert.InRange(In(p, w).Y, Top("Your pronouns"), Top("Replay folder")));
        Keep(w, $"settings-you-pronouns-{width}x720");
        pills[3].IsChecked = true;
        Assert.Equal(PlayerPronouns.They, vm.PlayerPronouns);
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task A_pick_changes_the_portrait_and_the_words_at_once() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, 860, 720);
        var field = w.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Coach's name");
        Assert.Equal(24, field.MaxLength);
        foreach (var coach in Enum.GetValues<CoachId>().Reverse())
        {
            CoachTiles(w)[(int)coach].IsChecked = true;
            w.UpdateLayout();
            var name = Coaches.Of(coach).Name;
            Assert.Equal((coach, Scene.Crew), (Portrait(w).Coach, Portrait(w).Scene));
            Assert.Equal(name, field.PlaceholderText);
            var texts = w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains($"{name} Debrief is listening.", texts);
            Assert.Contains($"First name only. The surname stays: {name} Debrief.", texts);
            Keep(w, $"settings-coach-portrait-{coach.ToString().ToLowerInvariant()}");
        }
        w.Close();
    }, CancellationToken.None);

    // ---- keyboard and screen reader ----

    static void Tap(Window w, PhysicalKey k) { w.KeyPressQwerty(k, RawInputModifiers.None); w.KeyReleaseQwerty(k, RawInputModifiers.None); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    [Fact]
    public Task Arrows_move_the_pick_and_the_focused_tile_has_the_paper_ring() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, 860, 720);
        var tiles = CoachTiles(w);
        Assert.True(tiles[0].Focus(NavigationMethod.Tab));
        foreach (var (key, to) in new[]
                 {
                     (PhysicalKey.ArrowRight, CoachId.Marzipan), (PhysicalKey.ArrowRight, CoachId.Jason), (PhysicalKey.ArrowDown, CoachId.Tm8),
                     (PhysicalKey.ArrowLeft, CoachId.Yuki), (PhysicalKey.ArrowUp, CoachId.Marzipan),
                 })
        {
            Tap(w, key);
            Assert.Equal(to, vm.Coach);
            Assert.Same(tiles[(int)to], w.FocusManager!.GetFocusedElement());
            var card = tiles[(int)to].GetVisualDescendants().OfType<Border>().First(b => b.Name == "card");
            Assert.Equal(2, card.BorderThickness.Left);
            Assert.Same(w.FindResource("PaperBrush"), card.BorderBrush);
        }
        Tap(w, PhysicalKey.ArrowUp); // nothing above the first row
        Assert.Equal(CoachId.Marzipan, vm.Coach);
        Assert.Equal([CoachId.Marzipan], tiles.Where(t => t.IsTabStop).Select(t => (CoachId)tiles.IndexOf(t))); // one Tab stop
        Keep(w, "settings-coach-focus");

        vm.Section = SettingsSection.You;
        Dispatcher.UIThread.RunJobs(); w.UpdateLayout();
        var pills = Pronouns(w);
        Assert.True(pills[0].Focus(NavigationMethod.Tab));
        Tap(w, PhysicalKey.ArrowRight);
        Assert.Equal(PlayerPronouns.He, vm.PlayerPronouns);
        Tap(w, PhysicalKey.ArrowRight);
        Assert.Equal(PlayerPronouns.She, vm.PlayerPronouns);
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task A_screen_reader_hears_name_words_and_state() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings { Coach = CoachId.Yuki, CoachFirstName = "Agnes" }) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, 860, 720);
        var heard = CoachTiles(w).Select(ControlAutomationPeer.CreatePeerForElement)
            .Select(p => (p.GetName(), p.GetHelpText(), p.GetProvider<ISelectionItemProvider>()!.IsSelected)).ToList();
        Assert.Equal(
        [
            ("John", "Honest and funny", false), ("Marzipan", "Soft and kind", false), ("Jason", "Calm and quiet", false),
            ("Vanessa", "Sassy and a diva", false), ("Agnes", "Acts like she doesn't care", true), ("Tm8", "Your average teammate", false),
        ], heard);
        vm.Section = SettingsSection.You;
        Dispatcher.UIThread.RunJobs(); w.UpdateLayout();
        Assert.Equal([("Not set", true), ("he/him", false), ("she/her", false), ("they/them", false)],
            Pronouns(w).Select(ControlAutomationPeer.CreatePeerForElement).Select(p => (p.GetName(), p.GetProvider<ISelectionItemProvider>()!.IsSelected)));
        w.Close();
    }, CancellationToken.None);

    // ---- motion ----

    [Fact]
    public Task The_picked_tile_wins_the_others_idle_and_one_timer_drives_them_all() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, 860, 720);
        var coaches = CoachTiles(w).Select(Art).ToList();
        Assert.All(coaches.Append(Portrait(w)), j => Assert.True(j.Animating));
        Assert.Equal(["proud", "idle", "idle", "idle", "idle", "idle"], coaches.Select(j => j.Director!.Clip.Name));
        Assert.Equal(0, coaches[0].Director!.T, 60.0);
        Assert.Equal(5, coaches.Skip(1).Select(j => Math.Round(j.Director!.T / 100)).Distinct().Count()); // each somewhere else in its loop
        Assert.True(FrameClock.Of(w).Running);

        vm.Coach = CoachId.Vanessa;
        foreach (var j in coaches) j.Advance(20);
        Assert.Equal(["idle-sit", "idle", "idle", "win", "idle", "idle"], coaches.Select(j => j.Director!.Clip.Name));
        w.Close();
        Assert.False(FrameClock.Of(w).Running);
    }, CancellationToken.None);

    /// <summary>Two windows at the same moment, the mouse in one of them: only the pupils on that tile differ, and never the picked coach's.</summary>
    [Fact]
    public Task A_coach_that_is_not_picked_looks_at_the_mouse_over_its_tile() => Session.Dispatch(() =>
    {
        bool[] Look(int over)
        {
            var times = new double[6]; // the window's own timer ticks too: the second window goes to the first one's clip times
            var pupils = new[] { true, false }.Select(mouse =>
            {
                var w = CoachSettings(new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach }, 860, 720);
                var tiles = CoachTiles(w);
                if (mouse) w.MouseMove(In(tiles[over], w).TopLeft + new Point(6, 6));
                var seen = tiles.Select((t, i) =>
                {
                    Art(t).Advance(mouse ? 600 : times[i] - Art(t).Frame!.T!.Value);
                    if (mouse) times[i] = Art(t).Frame!.T!.Value;
                    Assert.Equal(times[i], Art(t).Frame!.T!.Value, 9.0);
                    return Art(t).Frame!.Springs[3];
                }).ToList();
                w.Close();
                return seen;
            }).ToList();
            return [.. pupils[0].Zip(pupils[1], (m, still) => Math.Abs(m[0] - still[0]) + Math.Abs(m[1] - still[1]) > 1)];
        }
        Assert.Equal([false, false, false, false, true, false], Look(4));
        Assert.Equal([false, false, false, false, false, false], Look(0));
    }, CancellationToken.None);

    [Theory]
    [InlineData("game")]
    [InlineData("background")]
    [InlineData("motion off")]
    public Task Nothing_moves_in_Settings_while(string why) => Session.Dispatch(() =>
    {
        var main = new MainViewModel(new Settings());
        var vm = new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach, Updates = main };
        if (why == "motion off") MainWindow.Motion = false;
        try
        {
            var w = CoachSettings(vm, 860, 720);
            var all = CoachTiles(w).Select(Art).Append(Portrait(w)).ToList();
            if (why != "motion off") Assert.All(all, j => Assert.True(j.Animating));
            if (why == "game") main.GameRunning = true;
            if (why == "background") w.WindowState = WindowState.Minimized;
            Dispatcher.UIThread.RunJobs();
            Assert.All(all, j => Assert.False(j.Animating));
            Assert.All(all, j => Assert.NotNull(j.Frame)); // still pictures, not holes
            Assert.False(FrameClock.Of(w).Running);
            if (why != "background") Keep(w, $"settings-coach-still-{why.Replace(' ', '-')}");
            vm.Coach = CoachId.Tm8; // a pick still shows, without a clip
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(CoachId.Tm8, Portrait(w).Coach);
            Assert.False(FrameClock.Of(w).Running);
            if (why == "game") { main.GameRunning = false; Assert.All(all, j => Assert.True(j.Animating)); }
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>Another section open: the tiles stop with their section. The portrait goes on beside the list, and stops in a small window, which has no room for it.</summary>
    [Theory]
    [InlineData(860)]
    [InlineData(480)]
    public Task A_coach_that_is_not_on_screen_does_not_move(double width) => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings()) { Section = SettingsSection.Coach };
        var w = CoachSettings(vm, width, 720);
        var tiles = CoachTiles(w).Select(Art).ToList();
        Assert.All(tiles, j => Assert.True(j.Animating));
        vm.Section = SettingsSection.App;
        Dispatcher.UIThread.RunJobs(); w.UpdateLayout();
        Assert.All(tiles, j => Assert.False(j.Animating));
        Assert.Equal(width >= 640, FrameClock.Of(w).Running);
        vm.Section = SettingsSection.Coach;
        Dispatcher.UIThread.RunJobs(); w.UpdateLayout();
        Assert.All(CoachTiles(w).Select(Art), j => Assert.True(j.Animating));
        w.Close();
        Assert.False(FrameClock.Of(w).Running);
    }, CancellationToken.None);

    // ---- everywhere else ----

    public static TheoryData<CoachId> SixCoaches => [.. Enum.GetValues<CoachId>()];

    [Theory]
    [MemberData(nameof(SixCoaches))]
    public Task The_talk_view_shows_the_saved_coach(CoachId coach) => Session.Dispatch(() =>
    {
        var vm = new MainViewModel(new Settings { Coach = coach, CoachFirstName = "", ReplayFolderOverride = FakeReplayFolder, AiModel = "x", AiKeyProtected = "x" })
        { Clock = () => Now, GameRunning = true };
        vm.Refresh();
        foreach (var (size, width) in new[] { ("960x680", 960.0), ("720x680", 720.0) })
        {
            var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
            w.Show();
            Assert.Equal(coach, HeaderJohn(w).Coach);
            Assert.Same(CoachArt.Icon(coach), w.Icon);
            Assert.Contains($"{Coaches.Of(coach).Name} is watching. Save a replay and {Coaches.Of(coach).Pronouns.Will} have notes.",
                w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Keep(w, $"talk-{coach.ToString().ToLowerInvariant()}-{size}");
            w.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task The_share_card_shows_the_saved_coach() => Session.Dispatch(() =>
    {
        var seen = new HashSet<string>();
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            using var card = ShareCard.Render(new("Four double commits. Pick a lane.", "Loss 1–4 · ↓ Worse"), coach, $"{Coaches.Of(coach).Name} Debrief");
            using var ms = new MemoryStream();
            card.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Assert.True(seen.Add(Convert.ToBase64String(ms.ToArray())));
            if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { Length: > 0 } dir) continue;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, $"share-{coach.ToString().ToLowerInvariant()}.png"), ms.ToArray());
        }
    }, CancellationToken.None);

    /// <summary>Every picture the app asks for is there for every coach: John's stands in only if a file is missing.</summary>
    [Fact]
    public Task Every_coach_has_its_own_pictures() => Session.Dispatch(() =>
    {
        string[] files = ["john.svg", "john-couch.svg", "john-face.svg", "john-icon-16.svg", "john-icon-32.svg", "john-icon-256.svg", "tray/john-tray-notes-16.svg"];
        foreach (var coach in Enum.GetValues<CoachId>())
            foreach (var f in files)
                Assert.Equal(coach == CoachId.John ? $"/Assets/john/{f}" : $"/Assets/john/{coach.ToString().ToLowerInvariant()}/{f}", CoachArt.Path(coach, f));
        Assert.Equal("/Assets/john/expressions.svg", CoachArt.Path(CoachId.Yuki, "expressions.svg")); // not shipped per coach
    }, CancellationToken.None);
}
