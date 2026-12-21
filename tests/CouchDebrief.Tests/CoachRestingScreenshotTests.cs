using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>
/// Issue #61: the stages of docs/design-mockups/coach-resting-prototype/screens-chosen/ rendered from the real main window,
/// kept under SCREENSHOT_DIR/coach-resting when it is set: focused and in the background at 960×680 and 720×680, a 3× close-up
/// of the header sprite, the resting still in every tone, and motion off in front.
/// </summary>
[Collection(HeadlessUi.Name)]
public class CoachRestingScreenshotTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 24, 0);

    static MainViewModel Vm(CoachVariant coach, CoachTone tone, bool watching)
    {
        var vm = new MainViewModel(new Settings { AiModel = "some/model", AiKeyProtected = "x", CoachVariant = coach, CoachTone = tone })
        {
            Clock = () => Now, History = DashboardFixture.HistoryWithPast(Now), GameRunning = watching,
        };
        vm.Refresh();
        return vm;
    }

    static void Front(Window w)
    {
        w.Activate();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(w.IsActive);
    }

    /// <summary>Another app (the game) comes to the front: the headless window has no public way to lose focus.</summary>
    static void Away(Window w)
    {
        var deactivated = typeof(Avalonia.Platform.IWindowBaseImpl).GetProperty("Deactivated")!;
        ((Action)deactivated.GetValue(w.PlatformImpl)!).Invoke();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsActive);
    }

    static byte[] Png(Bitmap b)
    {
        using var ms = new MemoryStream();
        b.Save(ms, PngBitmapEncoderOptions.Default);
        return ms.ToArray();
    }

    static void Save(byte[] png, string name)
    {
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { } root) return;
        var dir = Path.Combine(root, "coach-resting");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
    }

    static byte[] Sprite(JohnView john)
    {
        using var bmp = new RenderTargetBitmap(new PixelSize(504, 378), new Vector(288, 288));
        bmp.Render(john);
        return Png(bmp);
    }

    static string Name(CoachVariant coach) => Coaches.DefaultFirst(coach).ToLowerInvariant();

    [Fact]
    public Task Focused_then_background_for_each_coach() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var coach in Enum.GetValues<CoachVariant>())
            foreach (var size in (int[])[960, 720])
            {
                var w = new MainWindow { DataContext = Vm(coach, CoachTone.Honest, watching: false), Width = size, Height = 680 };
                w.Show();
                var john = ScreenshotTests.HeaderJohn(w);
                Front(w);
                Assert.True(john.Animating);
                Assert.False(john.Resting);
                var focused = Png(w.CaptureRenderedFrame()!);
                var focusedSprite = Sprite(john);
                Save(focused, $"{Name(coach)}-01-focused-{size}x680");
                if (size == 960) Save(focusedSprite, $"{Name(coach)}-01-focused-sprite3x");

                Away(w);
                Assert.True(john.Resting);
                Assert.False(john.Animating);
                var background = Png(w.CaptureRenderedFrame()!);
                var backgroundSprite = Sprite(john);
                Save(background, $"{Name(coach)}-02-background-{size}x680");
                if (size == 960) Save(backgroundSprite, $"{Name(coach)}-02-background-sprite3x");
                Assert.NotEqual(focusedSprite, backgroundSprite); // the still is visibly different from the clip
                w.Close();
            }
    }, CancellationToken.None);

    [Fact]
    public Task Background_in_every_tone() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var tone in Enum.GetValues<CoachTone>())
            foreach (var coach in Enum.GetValues<CoachVariant>())
            {
                var w = new MainWindow { DataContext = Vm(coach, tone, watching: true), Width = 960, Height = 680 };
                w.Show(); // the headless window starts inactive: in the background
                var john = ScreenshotTests.HeaderJohn(w);
                Assert.True(john.Resting);
                Assert.Equal(tone, john.Tone);
                Save(Sprite(john), $"tone-{tone.ToString().ToLowerInvariant()}-{Name(coach)}-sprite3x");
                w.Close();
            }
    }, CancellationToken.None);

    [Fact]
    public Task Motion_off_in_front_keeps_the_held_pose() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var w = new MainWindow { DataContext = Vm(CoachVariant.He, CoachTone.Honest, watching: false), Width = 960, Height = 680 };
            w.Show();
            var john = ScreenshotTests.HeaderJohn(w);
            Front(w);
            Assert.False(john.Animating);
            Assert.False(john.Resting);
            Save(Sprite(john), "john-00-motion-off-focused-sprite3x");
            Away(w);
            Assert.True(john.Resting);
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
