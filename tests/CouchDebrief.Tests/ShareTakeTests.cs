using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Getting a take out of the app: the text that is copied and the picture card, with no player name on either.</summary>
public sealed class ShareTakeTests
{
    static readonly DateTime Now = new(2026, 12, 17, 21, 0, 0);

    static RocketLeagueMetrics Game() => new()
    {
        File = "a.replay", Date = "2026-12-17 20-40-00", Map = "Stadium_P", Me = "nightowl_rl", Result = "L", Score = "2-3",
        LengthSeconds = 300, TeamSize = 2, MyTeam = 0, Conceded = [],
        Players = new Dictionary<string, IReadOnlyDictionary<string, double>> { ["nightowl_rl"] = new Dictionary<string, double>() },
    };

    static (MainViewModel Vm, ReplayEntry Entry, List<string> Copied) Taken()
    {
        var copied = new List<string>();
        var vm = new MainViewModel(new Settings { AiKeyProtected = "x", AiModel = "m" })
        {
            Clock = () => Now, Wait = (_, _) => Task.CompletedTask,
        };
        vm.CopyText = t => { copied.Add(t); return Task.CompletedTask; };
        var e = new ReplayEntry("20:40", "Loss") { Saved = Now.AddMinutes(-5), Game = Game(), Take = "Two double commits in the last minute. Let them go first.", TakeState = TakeState.Ready };
        vm.Replays.Insert(0, e);
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.Latest))!.SetValue(vm, e);
        return (vm, e, copied);
    }

    [Fact]
    public async Task Copy_puts_the_take_the_score_and_the_site_on_the_clipboard_without_a_name()
    {
        var (vm, entry, copied) = Taken();
        Assert.NotNull(vm.HeroShare);
        Assert.True(Assert.IsType<TalkTake>(vm.Newest()).CanShare);
        await vm.CopyTakeCommand.ExecuteAsync(entry);
        var text = Assert.Single(copied);
        Assert.Equal("“Two double commits in the last minute. Let them go first.”\nLoss 2–3\nCouch Debrief, couchdebrief.com", text);
        Assert.DoesNotContain("nightowl", text);
        Assert.Equal("Copy", vm.CopyTakeLabel);
    }

    [Fact]
    public void Nothing_to_share_without_a_take()
    {
        var vm = new MainViewModel(new Settings()) { Clock = () => Now };
        vm.Refresh();
        Assert.Null(vm.HeroShare);
        Assert.IsType<TalkNow>(Assert.Single(vm.Talk));
    }

    [Fact]
    public Task The_card_is_1200_by_630() => ScreenshotTests.Session.Dispatch(() =>
    {
        var (vm, _, _) = Taken();
        using var card = ShareCard.Render(vm.HeroShare!, CoachVariant.He, CoachTone.Honest, "John Debrief");
        Assert.Equal(ShareCard.Width, card.PixelSize.Width);
        Assert.Equal(ShareCard.Height, card.PixelSize.Height);
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        card.Save(Path.Combine(dir, "share-card-take.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }, CancellationToken.None);
}
