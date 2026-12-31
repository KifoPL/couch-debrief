using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CouchDebrief.App;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using SkiaSharp;
using Xunit.Abstractions;

namespace CouchDebrief.Tests;

/// <summary>The rig of the six coaches against the approved drawings, their loops, and the tray.</summary>
[Collection(HeadlessUi.Name)]
public class CoachRigTests(ITestOutputHelper output)
{
    public static TheoryData<CoachId> Coaches => [.. Enum.GetValues<CoachId>()];
    static readonly double[] Times = [700, 1900, 3500, 5200];
    static readonly string Approved = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Fixtures/coach-rig"));

    /// <summary>One sheet: a row per clip, a column per time, on the page's background, <paramref name="view"/> of the stage in every cell.</summary>
    static SKBitmap Sheet(CoachId coach, (Scene Scene, string Clip)[] rows, Rect view, int w, int h)
    {
        using var rtb = new RenderTargetBitmap(new PixelSize(w * Times.Length, h * rows.Length));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#211F40")), new Rect(0, 0, w * Times.Length, h * rows.Length));
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < Times.Length; c++)
                {
                    var k = w / view.Width;
                    using (ctx.PushClip(new Rect(c * w, r * h, w, h)))
                    using (ctx.PushTransform(Matrix.CreateTranslation(-view.X, -view.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(c * w, r * h)))
                        JohnRig.Draw(ctx, ClipPlayback.At(coach, rows[r].Clip, Times[c]), CoachLook.Of(coach), rows[r].Scene);
                }
        }
        using var ms = new MemoryStream();
        rtb.Save(ms, PngBitmapEncoderOptions.Default);
        ms.Position = 0;
        return SKBitmap.Decode(ms);
    }

    void Matches(string name, SKBitmap port, int w, int h)
    {
        var worst = 0.0;
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is { } dir)
        {
            Directory.CreateDirectory(dir);
            using var f = File.Create(Path.Combine(dir, $"rig-{name}.png"));
            port.Encode(f, SKEncodedImageFormat.Png, 100);
        }
        using var approved = SKBitmap.Decode(Path.Combine(Approved, $"{name}.png"));
        Assert.Equal((approved.Width, approved.Height), (port.Width, port.Height));
        // Cell by cell: a missing flame is under 1% of one picture and would drown in the whole sheet.
        for (var y = 0; y < port.Height; y += h)
            for (var x = 0; x < port.Width; x += w)
            {
                using SKBitmap a = new(w, h), b = new(w, h);
                approved.ExtractSubset(a, new(x, y, x + w, y + h));
                port.ExtractSubset(b, new(x, y, x + w, y + h));
                var (_, off) = JohnGifTests.Diff(a, b);
                worst = Math.Max(worst, off);
                Assert.True(off < 0.004, $"{name}, row {y / h}, {Times[x / w]} ms: {off:P2} of pixels differ from the approved drawing");
            }
        output.WriteLine($"{name}: at most {worst:P2} of a picture differs");
    }

    /// <summary>Win, loss, idle and laugh on the couch, springs and effects included (John's own clips have their GIFs; here only his loss).</summary>
    [Theory]
    [MemberData(nameof(Coaches))]
    public Task The_couch_clips_match_the_approved_page(CoachId coach) => ScreenshotTests.Session.Dispatch(() =>
    {
        (Scene, string)[] rows = coach == CoachId.John ? [(Scene.Couch, "loss")]
            : [(Scene.Couch, "win"), (Scene.Couch, "loss"), (Scene.Couch, "idle"), (Scene.Couch, "laugh")];
        using var port = Sheet(coach, rows, new(-42, 0, 596, 487), 298, 244);
        Matches($"{coach.ToString().ToLowerInvariant()}-couch", port, 298, 244);
    }, CancellationToken.None);

    /// <summary>The Settings tile (idle, win) and the portrait with the hard hat and the tool.</summary>
    [Theory]
    [MemberData(nameof(Coaches))]
    public Task The_tile_and_the_portrait_match_the_approved_page(CoachId coach) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var port = Sheet(coach, [(Scene.Tile, "idle"), (Scene.Tile, "win"), (Scene.Crew, "idle")], new(-130, -130, 772, 772), 240, 240);
        Matches($"{coach.ToString().ToLowerInvariant()}-tile", port, 240, 240);
    }, CancellationToken.None);

    /// <summary>John's shared clips on every coach's own shell: a sheet to look at, and no two coaches alike.</summary>
    [Fact]
    public Task Every_coach_watches_takes_notes_and_sleeps_in_its_own_look() => ScreenshotTests.Session.Dispatch(() =>
    {
        var seen = new HashSet<string>();
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            using var port = Sheet(coach, [(Scene.Couch, "watching"), (Scene.Couch, "notes"), (Scene.Couch, "idle-sleep"), (Scene.Couch, "idle-doze-to-sleep")], new(-42, 0, 596, 487), 298, 244);
            using var data = port.Encode(SKEncodedImageFormat.Png, 100);
            Assert.True(seen.Add(Convert.ToBase64String(data.ToArray())));
            if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { } dir) continue;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, $"rig-{coach.ToString().ToLowerInvariant()}-shared.png"), data.ToArray());
        }
    }, CancellationToken.None);

    /// <summary>The loops of idle and win all differ, so no two tiles of Settings ever move as one.</summary>
    [Fact]
    public void The_six_loops_differ_in_length()
    {
        foreach (var clip in new[] { "idle", "win" })
            Assert.Equal(6, Enum.GetValues<CoachId>().Select(c => JohnClips.Of(c).Get(clip).Duration).Distinct().Count());
        Assert.Equal(6, new SettingsViewModel(new Settings()).CoachTiles.Select(t => t.StartAt).Distinct().Count());
    }

    /// <summary>Every coach has every state of the window.</summary>
    [Fact]
    public void Every_coach_has_every_clip()
    {
        foreach (var coach in Enum.GetValues<CoachId>())
            foreach (var clip in new[] { "idle", "idle-sleep", "idle-doze-to-sleep", "idle-cursor-follow", "watching", "notes", "win", "laugh", "loss" })
                Assert.True(JohnClips.Of(coach).Get(clip).Duration > 0, $"{coach} {clip}");
    }

    /// <summary>Still pictures only: while the game runs a reaction is held at a moment that shows it.</summary>
    [Fact]
    public void A_held_reaction_is_not_the_rest_face()
    {
        foreach (var coach in Enum.GetValues<CoachId>())
        {
            var rest = JohnDirector.Held(coach, null, false);
            foreach (var clip in new[] { "win", "laugh", "loss" })
            {
                var held = JohnDirector.Held(coach, clip, false);
                Assert.Contains(held.Channels, ch => ch is "body.rot" or "handR" or "lids" or "mouth" && !held[ch].SequenceEqual(rest[ch]));
            }
        }
    }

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
    public void Lashes_follow_the_lid_like_the_drawings(double yl, double yr, double sag, string drawn)
    {
        var want = drawn.Split(['M', 'Q', ' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var got = JohnRig.Lashes(yl, yr, sag, -1).SelectMany(l => (double[])[l.Base.X, l.Base.Y, l.Ctrl.X, l.Ctrl.Y, l.Tip.X, l.Tip.Y]).ToArray();
        Assert.Equal(want.Length, got.Length);
        for (var i = 0; i < want.Length; i++) Assert.True(Math.Abs(want[i] - got[i]) <= .051, $"number {i}: drawn {want[i]}, rig {got[i]:0.00}");

        // the right eye mirrors the left
        foreach (var (l, r) in JohnRig.Lashes(yl, yr, sag, -1).Zip(JohnRig.Lashes(yr, yl, sag, 1)))
            foreach (var (p, q) in new[] { (l.Base, r.Base), (l.Ctrl, r.Ctrl), (l.Tip, r.Tip) })
            {
                Assert.Equal(-p.X, q.X, 6);
                Assert.Equal(p.Y, q.Y, 6);
            }
    }

    // ---- tray and window icon ----

    [Fact]
    public Task Each_coach_has_its_own_tray_faces_and_window_icon() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var pose in (string[])["asleep", "smug", "unimpressed", "watching", "proud", "shocked", "notes", "roast"])
        {
            var icons = Enum.GetValues<CoachId>().Select(c => TrayJohn.Ico(pose, c)).ToList();
            Assert.Equal(6, icons.Select(Convert.ToBase64String).Distinct().Count());
            Assert.All(icons, i => Assert.Equal((16, 32), (i[6], i[22])));
            Assert.Same(TrayJohn.Icon(pose, CoachId.Yuki), TrayJohn.Icon(pose, CoachId.Yuki));
        }
        Assert.Equal(6, Enum.GetValues<CoachId>().Select(CoachArt.Icon).Distinct().Count());

        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { } dir) return;
        Directory.CreateDirectory(dir);
        foreach (var coach in Enum.GetValues<CoachId>())
            foreach (var pose in (string[])["asleep", "smug", "unimpressed", "watching", "proud", "shocked", "notes", "roast"])
            {
                var ico = TrayJohn.Ico(pose, coach);
                File.WriteAllBytes(Path.Combine(dir, $"tray-{coach.ToString().ToLowerInvariant()}-{pose}-32.png"), ico[BitConverter.ToInt32(ico, 34)..][..BitConverter.ToInt32(ico, 30)]);
            }
    }, CancellationToken.None);

    [Fact]
    public Task The_tray_switches_to_the_saved_coach() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(new Settings()) { GameRunning = true };
        var icon = new TrayIcon();
        var tray = new TrayJohn(icon, vm);
        Assert.Same(TrayJohn.Icon(vm.HeroPose), icon.Icon);
        foreach (var coach in Enum.GetValues<CoachId>().Reverse())
        {
            vm.Settings = vm.Settings with { Coach = coach };
            Assert.Same(TrayJohn.Icon(vm.HeroPose, coach), icon.Icon);
        }
        Assert.Equal(vm.HeroPose, tray.Pose);
    }, CancellationToken.None);
}
