using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>The coach picker in Settings (three tiles under "Your coach"), and the picked coach's art everywhere it shows.</summary>
public partial class ScreenshotTests
{
    static List<RadioButton> CoachTiles(Window w) =>
        [.. w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("coach"))];

    /// <summary>The three tone faces, top to bottom.</summary>
    static string[] Portraits(Window w)
    {
        w.UpdateLayout();
        return [.. w.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>()
            .Where(s => s.FindAncestorOfType<RadioButton>() is { GroupName: "tone" }).Select(s => s.Source ?? "")];
    }

    [Theory]
    [InlineData("01-he-as-opened")]
    [InlineData("02-she-picked")]
    [InlineData("03-they-picked")]
    [InlineData("04-she-renamed")]
    public Task Settings_coach_picker_renders(string stage) => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings { ReplayFolderOverride = FakeReplayFolder, AiModel = "x", AiKeyProtected = "x" });
        switch (stage)
        {
            case "02-she-picked": vm.IsShe = true; break;
            case "03-they-picked": vm.IsThey = true; break;
            case "04-she-renamed": vm.IsShe = true; vm.CoachFirstName = "Agnes"; break;
        }
        var (name, variant) = stage switch
        {
            "02-she-picked" => ("Jane", CoachVariant.She),
            "03-they-picked" => ("Jules", CoachVariant.They),
            "04-she-renamed" => ("Agnes", CoachVariant.She),
            _ => ("John", CoachVariant.He),
        };
        foreach (var (size, width, full) in new[] { ("600x720", 600.0, false), ("480x720", 480.0, false), ("600-full", 600.0, true) })
        {
            var w = Open(() => new SettingsWindow { DataContext = vm }, width, 720, full, $"coach {stage} {size}");
            var tiles = CoachTiles(w);
            string[] names = [vm.HeName + ", he/him", vm.SheName + ", she/her", vm.TheyName + ", they/them"];
            Assert.Equal(names, tiles.Select(AutomationProperties.GetName));
            Assert.Equal(stage == "04-she-renamed" ? "Agnes, she/her" : "Jane, she/her", names[1]);
            Assert.Single(tiles.Select(t => t.GroupName).Distinct());
            Assert.Equal((int)variant, tiles.FindIndex(t => t.IsChecked == true));
            Assert.Single(tiles, t => t.IsChecked == true);
            Assert.Equal("Which coach", AutomationProperties.GetName((Control)tiles[0].GetVisualParent()!));
            Assert.Contains($"{name} Debrief is listening.", w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            foreach (var t in tiles) // side by side, nothing past the window's edge
            {
                var right = t.TranslatePoint(new Point(t.Bounds.Width, 0), w)!.Value.X;
                Assert.True(right <= width - 32 + 0.5, $"{stage} {size}: tile ends at {right}");
                Assert.True(t.Bounds.Width >= 100, $"{stage} {size}: tile only {t.Bounds.Width} wide");
            }
            Keep(w, $"settings-coach-{stage}-{size}");
            w.Close();
        }
    }, CancellationToken.None);

    /// <summary>The header engineer and the tone faces turn into the picked coach before Save (her lashes, their freckles).</summary>
    [Fact]
    public Task Settings_art_previews_the_picked_coach_before_save() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings { CoachTone = CoachTone.Savage });
        var w = new SettingsWindow { DataContext = vm, Width = 600, Height = 720 };
        w.Show();
        Assert.DoesNotContain("lash-left", Source(w, "EngineerJohn"));
        Assert.All(Portraits(w), p => Assert.DoesNotContain("lash-left", p));

        vm.IsShe = true;
        Assert.Contains("engineer-lash-left", Source(w, "EngineerJohn"));
        Assert.Contains("#EE3D2A", Source(w, "EngineerJohn"), StringComparison.OrdinalIgnoreCase); // still the tone's colours
        Assert.Equal(3, Portraits(w).Length);
        Assert.All(Portraits(w), p => Assert.Contains("lash-left", p));

        vm.IsThey = true;
        Assert.Contains("freckles-left", Source(w, "EngineerJohn"));
        Assert.All(Portraits(w), p => Assert.Contains("freckles-left", p));
        w.Close();
    }, CancellationToken.None);

    /// <summary>Each tile takes keyboard focus and shows the 2 px Paper ring; arrows and Space pick within the group.</summary>
    [Fact]
    public Task Keyboard_focus_reaches_every_coach_with_the_paper_ring() => Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(new Settings());
        var w = new SettingsWindow { DataContext = vm, Width = 480, Height = 720 };
        w.Show();
        var tiles = CoachTiles(w);
        var paper = (IBrush)w.FindResource("PaperBrush")!;
        foreach (var t in tiles)
        {
            Assert.True(t.Focus(NavigationMethod.Tab));
            w.UpdateLayout();
            var card = t.GetVisualDescendants().OfType<Border>().First(b => b.Name == "card");
            Assert.Equal(new Thickness(2), card.BorderThickness);
            Assert.Same(paper, card.BorderBrush);
            w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.True(t.IsChecked);
        }
        Assert.True(vm.IsThey);
        w.Close();
    }, CancellationToken.None);

    /// <summary>The tone portraits are the picked coach's drawings in their own colours whatever tone is picked; only the coach is tinted.</summary>
    [Fact]
    public Task Coach_tone_portraits_are_not_tinted() => Session.Dispatch(() =>
    {
        foreach (var variant in Enum.GetValues<CoachVariant>())
        {
            var w = new SettingsWindow { DataContext = new SettingsViewModel(new Settings { CoachTone = CoachTone.Savage, CoachVariant = variant }), Width = 600, Height = 720 };
            w.Show();
            var folder = variant == CoachVariant.He ? "" : $"{variant.ToString().ToLowerInvariant()}/";
            Assert.Equal([.. new[] { "gentle", "honest", "savage" }.Select(t => Drawn($"/Assets/john/{folder}john-tone-{t}.svg"))], Portraits(w));
            w.Close();
        }
    }, CancellationToken.None);

    static string Drawn(string asset)
    {
        using var reader = new StreamReader(Avalonia.Platform.AssetLoader.Open(new Uri($"avares://CouchDebrief{asset}")));
        return reader.ReadToEnd();
    }

    [Fact]
    public Task A_coach_without_a_drawing_falls_back_to_johns() => Session.Dispatch(() =>
    {
        Assert.Equal("/Assets/john/she/john-tone-gentle.svg", CouchDebrief.App.CoachArt.Path(CoachVariant.She, "john-tone-gentle.svg"));
        Assert.Equal("/Assets/john/they/tray/john-tray-notes-16.svg", CouchDebrief.App.CoachArt.Path(CoachVariant.They, "tray/john-tray-notes-16.svg"));
        Assert.Equal("/Assets/john/expressions.svg", CouchDebrief.App.CoachArt.Path(CoachVariant.She, "expressions.svg")); // not shipped per coach
        Assert.Equal("/Assets/john/john.svg", CouchDebrief.App.CoachArt.Path(CoachVariant.He, "john.svg"));
    }, CancellationToken.None);

    /// <summary>The dashboard: the saved coach on the couch says their pronoun line; the header rig draws them.</summary>
    [Theory]
    [InlineData(CoachVariant.He)]
    [InlineData(CoachVariant.She)]
    [InlineData(CoachVariant.They)]
    public Task Dashboard_shows_the_saved_coach(CoachVariant variant) => Session.Dispatch(() =>
    {
        var vm = new MainViewModel(new Settings { CoachVariant = variant, CoachFirstName = "", ReplayFolderOverride = FakeReplayFolder, AiModel = "x", AiKeyProtected = "x" })
        { Clock = () => Now, GameRunning = true };
        vm.Refresh();
        foreach (var (size, width) in new[] { ("960x680", 960.0), ("720x680", 720.0) })
        {
            var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
            w.Show();
            Assert.Equal(variant, HeaderJohn(w).Variant);
            Assert.Contains($"{Coaches.DefaultFirst(variant)} is watching. Save a replay and {Coaches.PronounsOf(variant).Will} have notes.",
                w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Keep(w, $"main-coach-{variant.ToString().ToLowerInvariant()}-{size}");
            w.Close();
        }
    }, CancellationToken.None);
}
