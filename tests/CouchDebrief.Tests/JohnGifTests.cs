using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CouchDebrief.App.John;
using CouchDebrief.Core;
using SkiaSharp;
using Xunit.Abstractions;

namespace CouchDebrief.Tests;

/// <summary>
/// The ported rig against the approved GIFs (Fixtures/john-gifs, 336 x 252, 30 fps on
/// #FFF9F2): frame i of a GIF is <c>JOHN.frame(clip, i * 1000 / 30)</c>, so the port renders the same times and compares.
/// Set SCREENSHOT_DIR to keep side-by-side PNGs.
/// </summary>
[Collection(HeadlessUi.Name)]
public class JohnGifTests(ITestOutputHelper output)
{
    internal static readonly string Gifs = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Fixtures/john-gifs"));

    /// <summary>The GIF's frames, composited (later frames only store what changed).</summary>
    internal static List<SKBitmap> GifFrames(string clip)
    {
        using var codec = SKCodec.Create(Path.Combine(Gifs, $"{clip}.gif"));
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var frames = new List<SKBitmap>();
        for (var i = 0; i < codec.FrameCount; i++)
        {
            var bmp = new SKBitmap(info);
            var prior = codec.FrameInfo[i].RequiredFrame;
            if (prior >= 0) frames[prior].CopyTo(bmp);
            codec.GetPixels(info, bmp.GetPixels(), new SKCodecOptions(i, prior));
            frames.Add(bmp);
        }
        return frames;
    }

    /// <summary>A frame of the port at the GIF's size on its background.</summary>
    internal static SKBitmap Render(JohnFrame frame, CoachLook look, int w = 336, int h = 252)
    {
        using var rtb = new RenderTargetBitmap(new PixelSize(w, h));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#FFF9F2")), new Rect(0, 0, w, h));
            var k = w / JohnRig.Stage.Width;
            using (ctx.PushTransform(Matrix.CreateTranslation(-JohnRig.Stage.X, -JohnRig.Stage.Y) * Matrix.CreateScale(k, k)))
                JohnRig.Draw(ctx, frame, look);
        }
        using var ms = new MemoryStream();
        rtb.Save(ms, PngBitmapEncoderOptions.Default);
        ms.Position = 0;
        return SKBitmap.Decode(ms);
    }

    /// <summary>Mean channel difference (0..255) and the share of pixels off by more than 64 in some channel.</summary>
    internal static (double Mean, double Off) Diff(SKBitmap a, SKBitmap b)
    {
        double sum = 0;
        var off = 0;
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
            {
                SKColor p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                int dr = Math.Abs(p.Red - q.Red), dg = Math.Abs(p.Green - q.Green), db = Math.Abs(p.Blue - q.Blue);
                sum += (dr + dg + db) / 3.0;
                if (Math.Max(dr, Math.Max(dg, db)) > 64) off++;
            }
        var n = a.Width * (double)a.Height;
        return (sum / n, off / n);
    }

    static void KeepPair(string name, SKBitmap gif, SKBitmap port)
    {
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { } dir) return;
        Directory.CreateDirectory(dir);
        using var pair = new SKBitmap(gif.Width * 2, gif.Height);
        using (var c = new SKCanvas(pair)) { c.DrawImage(SKImage.FromBitmap(gif), 0, 0, SKSamplingOptions.Default, null); c.DrawImage(SKImage.FromBitmap(port), gif.Width, 0, SKSamplingOptions.Default, null); }
        using var f = File.Create(Path.Combine(dir, $"{name}.png"));
        pair.Encode(f, SKEncodedImageFormat.Png, 100);
    }

    public static TheoryData<string> Clips => ["idle-sit", "idle-sleep", "idle-doze-to-sleep", "idle-cursor-follow", "watching", "notes", "roast-gentle", "proud"];

    /// <summary>Every 15th frame (half a second apart) of every clip matches the approved GIF, springs included.</summary>
    [Theory]
    [MemberData(nameof(Clips))]
    public Task Port_matches_the_approved_gif(string name) => ScreenshotTests.Session.Dispatch(() =>
    {
        var clip = JohnClips.Of(CoachId.John).Get(name);
        // this one was filmed in the lighter coral of a setting that is gone
        var look = name != "roast-gentle" ? CoachLook.Of(CoachId.John) : CoachLook.Of(CoachId.John) with
        { Shell = Brush("#FF8468"), Shade = Brush("#E25C48"), Lid = Brush("#E25C48"), MouthShadow = Brush("#E25C48") };
        static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
        var gif = GifFrames(name);
        var play = new ClipPlayback(clip);
        var worst = (Mean: 0.0, Off: 0.0, Frame: 0);
        for (var i = 0; i < gif.Count; i++)
        {
            var frame = play.Frame(i * 1000.0 / 30); // step every frame, as the GIF capture did
            if (i % 15 != 0) continue;
            using var port = Render(frame, look);
            var (mean, off) = Diff(gif[i], port);
            if (off > worst.Off) worst = (mean, off, i);
            KeepPair($"john-gif-{name}-{i:000}", gif[i], port);
        }
        output.WriteLine($"{name}: worst frame {worst.Frame} ({worst.Frame * 1000 / 30} ms): mean {worst.Mean:0.00}, {worst.Off:P2} of pixels off");
        foreach (var g in gif) g.Dispose();
        Assert.True(worst.Off < 0.02, $"{name} frame {worst.Frame}: {worst.Off:P2} of pixels differ from the GIF");
    }, CancellationToken.None);
}
