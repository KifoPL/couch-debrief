using Avalonia.Headless;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The "You" section in every stage of every flow, at 600x720, 480x720 and full height, nothing cut off.</summary>
[Collection(HeadlessUi.Name)]
public class PlayerPickerScreenshotTests
{
    const string Kestrel = "epic:a1b2c3d4e5f60718293a4b5c6d7e8f90"; // Epic, OnlineID 0
    const string Nightowl = "76561198000000002";                    // Steam duo partner

    static readonly PlayerIdentity.Candidate[] Found =
    [
        new(Kestrel, "Kestrel", "Epic", 15, 15), new(Nightowl, "nightowl_rl", "Steam", 11, 15),
        new("76561198000000003", "Marrow", "Steam", 3, 15), new("4471902381156627412", "boost.goblin", "PlayStation", 2, 15),
    ];
    /// <summary>Detection picked the duo partner: they saved the replays on a shared PC, so they are in all 15.</summary>
    static readonly PlayerIdentity.Candidate[] Wrong =
    [
        new(Nightowl, "nightowl_rl", "Steam", 15, 15), new(Kestrel, "Kestrel", "Epic", 14, 15),
        new("76561198000000003", "Marrow", "Steam", 3, 15), new("4471902381156627412", "boost.goblin", "PlayStation", 2, 15),
    ];
    /// <summary>A fixed duo: both in all 12 replays, so detection has no clear winner.</summary>
    static readonly PlayerIdentity.Candidate[] Unsure =
    [
        new(Kestrel, "Kestrel", "Epic", 12, 12), new(Nightowl, "nightowl_rl", "Steam", 12, 12), new("76561198000000003", "Marrow", "Steam", 2, 12),
    ];

    static readonly Settings Base = new() { ReplayFolderOverride = ScreenshotTests.FakeReplayFolder, AiModel = "anthropic/claude-sonnet-5.5", AiKeyProtected = "x" };

    static void Shoot(SettingsViewModel vm, string stage)
    {
        foreach (var (size, width, full) in new[] { ("600x720", 600.0, false), ("480x720", 480.0, false), ("600-full", 600.0, true) })
        {
            var w = ScreenshotTests.Open(() => new SettingsWindow { DataContext = vm }, width, 720, full, $"{stage} {size}");
            Assert.Equal(vm.ShowPlayerRow, w.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Any(b => b.IsEffectivelyVisible && b.Content as string == "That's not me"));
            var rows = w.GetVisualDescendants().OfType<Avalonia.Controls.RadioButton>().Where(r => r.Classes.Contains("player") && r.IsEffectivelyVisible).ToList();
            Assert.Equal(vm.PickerOpen ? vm.Players.Count : 0, rows.Count);
            Assert.True(rows.Count(r => r.IsChecked == true) <= 1);
            ScreenshotTests.Keep(w, $"player-{stage}-{size}");
            w.Close();
        }
    }

    [Fact]
    public Task Every_stage_renders() => ScreenshotTests.Session.Dispatch(() =>
    {
        SettingsWindow.Motion = false; // a frame never catches the list mid-reveal
        try
        {
            // detect: Settings opened while detection still runs, then detection lands with the window open.
            var app = Base;
            var vm = new SettingsViewModel(Base, () => app);
            vm.SetPlayers([], null, stillLooking: true);
            Shoot(vm, "detect-01-looking");
            app = app with { PlayerId = Kestrel, PlayerName = "Kestrel", DetectedPlayerId = Kestrel };
            vm.SetPlayers(Found, Kestrel);
            Shoot(vm, "detect-02-found");
            // ...the user changes the tone and saves: the detected player stays; reopening shows them.
            vm.IsSavage = true;
            Settings? saved = null;
            vm.Saved += s => saved = s;
            vm.SaveCommand.Execute(null);
            Assert.Equal(Kestrel, saved?.PlayerId);
            Assert.False(saved!.PlayerPicked);
            vm = new SettingsViewModel(saved);
            vm.SetPlayers(Found, saved.Detected);
            Shoot(vm, "detect-03-reopened-after-save");

            // notme: detection picked the duo partner; "That's not me", pick yourself, reopen after Save.
            vm = new SettingsViewModel(Base with { PlayerId = Nightowl, PlayerName = "nightowl_rl" });
            vm.SetPlayers(Wrong, Nightowl);
            Shoot(vm, "notme-01-found-wrong");
            vm.NotMeCommand.Execute(null);
            Shoot(vm, "notme-02-picker-open");
            vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));
            Shoot(vm, "notme-03-picked");
            var picked = Base with { PlayerId = Kestrel, PlayerName = "Kestrel", PlayerPicked = true, DetectedPlayerId = Nightowl };
            vm = new SettingsViewModel(picked);
            vm.SetPlayers(Wrong, picked.Detected);
            Shoot(vm, "notme-04-reopened");
            vm.NotMeCommand.Execute(null);
            Assert.Equal("nightowl_rl", vm.Players.Single(p => p.IsDetected).Name);
            Shoot(vm, "notme-05-reopened-list");

            // unsure: a fixed duo; the list opens by itself.
            vm = new SettingsViewModel(Base);
            vm.SetPlayers(Unsure, null);
            Shoot(vm, "unsure-01-which-one");
            vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));
            Shoot(vm, "unsure-02-picked");

            // empty: no replays in the folder yet.
            vm = new SettingsViewModel(Base);
            vm.SetPlayers([], null);
            Shoot(vm, "empty-01-no-replays");
        }
        finally { SettingsWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task Esc_closes_the_list() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new SettingsViewModel(Base with { PlayerId = Nightowl, PlayerName = "nightowl_rl" });
        vm.SetPlayers(Wrong, Nightowl);
        vm.NotMeCommand.Execute(null);
        var w = new SettingsWindow { DataContext = vm, Width = 600, Height = 720 };
        w.Show();

        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);

        Assert.False(vm.PickerOpen);
        w.Close();
    }, CancellationToken.None);
}
