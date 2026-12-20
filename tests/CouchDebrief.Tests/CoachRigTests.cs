using Avalonia;
using Avalonia.Controls;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using SkiaSharp;

namespace CouchDebrief.Tests;

/// <summary>The header rig and the tray for Jane (lashes) and Jules (freckles): every clip, every tone, the saved coach's tray set.</summary>
[Collection(HeadlessUi.Name)]
public class CoachRigTests
{
    /// <summary>
    /// The lash rule of the coach art README gives the artist's own lashes (left eye, 512 frame) from each expression's
    /// upper lid triplet: on the lid edge, on the well's top edge past the lid's end, and standing up from a closed eye.
    /// </summary>
    [Theory]
    [InlineData(-13, -7, 0, "M-20,-11.6 Q-20.4,-20.9 -22.4,-28.4 M-34,-12.5 Q-35.7,-23.3 -44,-29.8 M-47,-12.9 Q-49.7,-22.5 -61.2,-24")] // smug
    [InlineData(-2, -2, 0, "M-20,-2 Q-20.4,-11.3 -22.4,-18.8 M-34,-2 Q-35.7,-12.9 -44,-19.3 M-47,-2 Q-49.7,-11.5 -61.2,-13.1")] // unimpressed
    [InlineData(-44, -44, 0, "M-20,-44 Q-20.4,-53.3 -22.4,-60.8 M-34,-42 Q-35.7,-52.8 -44,-59.3 M-47,-26.6 Q-49.7,-36.1 -61.2,-37.7")] // watching
    [InlineData(10, 10, 10, "M-20,16.5 Q-20.4,7.2 -22.4,-0.3 M-34,14.6 Q-35.7,3.7 -44,-2.7 M-47,11.8 Q-49.7,2.2 -61.2,0.7")] // blink
    [InlineData(-40, -40, -6, "M-20,-43.2 Q-20.4,-52.6 -22.4,-60.1 M-34,-40.6 Q-35.7,-51.5 -44,-57.9 M-47,-26.6 Q-49.7,-36.1 -61.2,-37.7")] // proud
    public void Her_lashes_follow_the_lid_like_the_drawings(double yl, double yr, double sag, string drawn)
    {
        var want = drawn.Split(['M', 'Q', ' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var got = JohnRig.Lashes(yl, yr, sag, -1).SelectMany(l => (double[])[l.Base.X, l.Base.Y, l.Ctrl.X, l.Ctrl.Y, l.Tip.X, l.Tip.Y]).ToArray();
        Assert.Equal(want.Length, got.Length);
        for (var i = 0; i < want.Length; i++) Assert.True(Math.Abs(want[i] - got[i]) <= .051, $"number {i}: drawn {want[i]}, rig {got[i]:0.00}");

        // the right eye mirrors the left
        var left = JohnRig.Lashes(yl, yr, sag, -1);
        var right = JohnRig.Lashes(yr, yl, sag, 1);
        foreach (var (l, r) in left.Zip(right))
            foreach (var (p, q) in new[] { (l.Base, r.Base), (l.Ctrl, r.Ctrl), (l.Tip, r.Tip) })
            {
                Assert.Equal(-p.X, q.X, 6);
                Assert.Equal(p.Y, q.Y, 6);
            }
    }

    /// <summary>Every clip plays for every coach in every tone: John unchanged, Jane with lashes, Jules with freckles, none of them broken.</summary>
    [Fact]
    public Task Every_coach_plays_every_clip_in_every_tone() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var (name, clip) in JohnClips.All)
            foreach (var tone in Enum.GetValues<CoachTone>())
            {
                var frame = ClipPlayback.At(name, clip.Duration / 2);
                using var he = Render(frame, tone, CoachVariant.He);
                using var john = JohnGifTests.Render(frame, tone, 168, 126);
                Assert.Equal(0, JohnGifTests.Diff(he, john).Mean); // the default draw is John exactly as before
                foreach (var v in (CoachVariant[])[CoachVariant.She, CoachVariant.They])
                {
                    using var other = Render(frame, tone, v);
                    var (mean, _) = JohnGifTests.Diff(he, other);
                    Assert.True(mean is > 0 and < 2, $"{name} {tone} {v}: mean difference {mean:0.00} from John");
                }
            }
    }, CancellationToken.None);

    /// <summary>Freckles sit in the tone's shade: Savage's darker shade on Jules's cheeks, never the drawn one.</summary>
    [Fact]
    public Task Their_freckles_take_the_tone_shade() => ScreenshotTests.Session.Dispatch(() =>
    {
        var frame = ClipPlayback.At("watching", 0);
        static int Count(SKBitmap b, string hex) => b.Pixels.Count(p => p == SKColor.Parse(hex));
        using var john = Render(frame, CoachTone.Savage, CoachVariant.He, 4);
        using var jules = Render(frame, CoachTone.Savage, CoachVariant.They, 4);
        Assert.True(Count(jules, "#BC2618") > Count(john, "#BC2618") + 100, "six freckles add Savage shade");
        Assert.Equal(0, Count(jules, "#D43D22"));
    }, CancellationToken.None);

    static SKBitmap Render(JohnFrame frame, CoachTone tone, CoachVariant variant, int scale = 1)
    {
        int w = 168 * scale, h = 126 * scale;
        using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#FFF9F2")), new Rect(0, 0, w, h));
            var k = w / JohnRig.Stage.Width;
            using (ctx.PushTransform(Matrix.CreateTranslation(-JohnRig.Stage.X, -JohnRig.Stage.Y) * Matrix.CreateScale(k, k)))
                JohnRig.Draw(ctx, frame, tone, variant);
        }
        using var ms = new MemoryStream();
        rtb.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        ms.Position = 0;
        return SKBitmap.Decode(ms);
    }

    [Fact]
    public Task Each_coach_has_its_own_tray_faces() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var pose in (string[])["asleep", "smug", "unimpressed", "watching", "proud", "shocked", "notes", "roast"])
        {
            var john = TrayJohn.Ico(pose);
            var jane = TrayJohn.Ico(pose, CoachVariant.She);
            var jules = TrayJohn.Ico(pose, CoachVariant.They);
            Assert.Equal(john, TrayJohn.Ico(pose, CoachVariant.He));
            Assert.NotEqual(john, jane);
            Assert.NotEqual(john, jules);
            Assert.NotEqual(jane, jules);
            Assert.Equal((16, 32), (jane[6], jane[22]));
            Assert.Same(TrayJohn.Icon(pose, CoachVariant.She), TrayJohn.Icon(pose, CoachVariant.She));
        }
    }, CancellationToken.None);

    [Fact]
    public Task The_tray_switches_to_the_saved_coach() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(new Settings()) { GameRunning = true };
        var icon = new TrayIcon();
        var tray = new TrayJohn(icon, vm);
        Assert.Same(TrayJohn.Icon(vm.HeroPose), icon.Icon);

        vm.Settings = vm.Settings with { CoachVariant = CoachVariant.They };
        Assert.Same(TrayJohn.Icon(vm.HeroPose, CoachVariant.They), icon.Icon);
        vm.Settings = vm.Settings with { CoachVariant = CoachVariant.She, CoachTone = CoachTone.Savage };
        Assert.Same(TrayJohn.Icon(vm.HeroPose, CoachVariant.She), icon.Icon); // not tinted: one icon per coach and face
        Assert.Equal(vm.HeroPose, tray.Pose);
    }, CancellationToken.None);
}
