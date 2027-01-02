using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using Xunit.Abstractions;
using static CouchDebrief.Tests.AskFixture;
using Night = CouchDebrief.Tests.StreamTalkTests.Night;

namespace CouchDebrief.Tests;

/// <summary>What can go wrong while the words of the coach come in: changed text, two bubbles at once, a scrolled thread, other scripts, a long evening.</summary>
[Collection(HeadlessUi.Name)]
public class CoachBubbleAttackTests(ITestOutputHelper output)
{
    const string Long = "Not that I was counting, but you sat on empty a lot. If your mate's going, peel off and grab the corner boost on the way back.";

    static Task Ui(Action<Frames> body) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var frames = new Frames();
        MainWindow.Motion = true;
        body(frames);
    }, CancellationToken.None);

    static MainWindow Open(MainViewModel vm, double width = 960, double height = 680)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        w.Activate();
        Frames.Settle(w);
        return w;
    }

    static T In<T>(Window w, string name) where T : Control => w.FindControl<TalkView>("TalkPane")!.FindControl<T>(name)!;
    static CoachBubble Bubble(Window w, TalkItem item) => w.GetVisualDescendants().OfType<CoachBubble>().Single(b => b.DataContext == item);
    static JohnWords Words(Window w, TalkItem item) => Bubble(w, item).GetVisualDescendants().OfType<JohnWords>().Single();
    static bool Runs(Window w) => FrameClock.Of(w).Running;

    static Night Playing(int older = 0)
    {
        var n = new Night(older: older);
        n.Takes[0].Ends("Zero missed shots, huh.");
        return n;
    }

    static StreamTalkTests.Reply Asked(Night n)
    {
        var asked = n.Takes.Count;
        n.Read.SetResult();
        for (var i = 0; i < 2000 && n.Takes.Count == asked; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        return n.Takes[^1];
    }

    static RenderTargetBitmap Draw(Visual v)
    {
        var frame = new RenderTargetBitmap(PixelSize.FromSize(v.Bounds.Size, 2), new(192, 192));
        frame.Render(v);
        return frame;
    }

    static byte[] Png(Window w, TalkItem item)
    {
        Frames.Settle(w);
        using var frame = Draw((Visual)Bubble(w, item).GetVisualParent()!);
        using var to = new MemoryStream();
        frame.Save(to, PngBitmapEncoderOptions.Default);
        return to.ToArray();
    }

    /// <summary>The bubbles look like those of a window that never moved.</summary>
    static void Complete(Window w, MainViewModel vm, params TalkItem[] items)
    {
        var shown = items.Select(i => Png(w, i)).ToList();
        MainWindow.Motion = false;
        try
        {
            var plain = Open(vm, w.Width, w.Height);
            for (var i = 0; i < items.Length; i++)
            {
                Assert.False(Words(w, items[i]).Live);
                Assert.Equal(Png(plain, items[i]), shown[i]);
            }
            plain.Close();
        }
        finally { MainWindow.Motion = true; }
    }

    /// <summary>How much paper-coloured ink the words have.</summary>
    static int Ink(JohnWords words)
    {
        using var frame = Draw(words);
        var (wide, high) = (frame.PixelSize.Width, frame.PixelSize.Height);
        if (wide == 0 || high == 0) return 0;
        var pixels = new byte[wide * high * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { frame.CopyPixels(new PixelRect(0, 0, wide, high), pin.AddrOfPinnedObject(), pixels.Length, wide * 4); }
        finally { pin.Free(); }
        var ink = 0;
        for (var i = 3; i < pixels.Length; i += 4) if (pixels[i] > 128) ink++;
        return ink;
    }

    /// <summary>The bubble is there while the replay is read, before its game is known; the link under it then says how many goals there were.</summary>
    [Fact]
    public Task The_link_to_the_goals_has_their_number() => Ui(frames =>
    {
        TaskCompletionSource<RocketLeague.RocketLeagueMetrics?> read = new();
        var of = Vm(running: true, saved: false);
        var vm = new MainViewModel(of.Settings)
        {
            History = of.History, HistoryRead = true, Clock = () => Now, GameStartedAt = () => Now.AddMinutes(-49), GameRunning = true,
            Analyze = (_, _) => read.Task, AskCoach = (_, _, _) => Task.FromResult("Call it."),
        };
        vm.Refresh();
        var w = Open(vm);
        var saving = vm.OnReplaySaved("1");
        frames.Run(w, 200);
        read.SetResult(Tonight[2]);
        for (var i = 0; i < 2000 && !saving.IsCompleted; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        frames.Run(w, 3000);
        var links = w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string).ToList();
        w.Close();
        Assert.Contains("See the 4 goals against", links);
    });

    /// <summary>The source takes back or changes words it already sent.</summary>
    [Theory]
    [InlineData("One two three four five six ", "One two "), InlineData("One two three ", "Uno due tre quattro "), InlineData("One two three four ", "One"), InlineData("One two three ", "Eins\n\nzwei\ndrei vier ")]
    public Task Text_that_is_changed_is_complete(string first, string then) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        ai.Says(first);
        frames.Run(w, 250);
        n.Go(.3);
        ai.Says(then);
        frames.Run(w, 100);
        n.Go(.3);
        ai.Ends(then.Trim() + " and the end.");
        frames.Run(w, 3000);
        Assert.Equal(then.Trim() + " and the end.", Words(w, n.Answer).Text);
        Complete(w, n.Vm, n.Answer);
        w.Close();
    });

    /// <summary>A take and an answer come in at the same time, in turns; then the coach is changed in the middle of both.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task Two_bubbles_at_once(bool otherCoach) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        frames.Run(w, 300);
        var take = Asked(n);
        var answer = n.Ask();
        frames.Run(w, 300);
        var (t, a) = (n.Bubble<TalkTake>(), n.Answer);
        var (bt, ba) = (Bubble(w, t), Bubble(w, a));
        var words = Long.Split(' ');
        for (var i = 1; i < words.Length; i++)
        {
            (i % 2 == 0 ? take : answer).Says(string.Join(' ', words[..i]) + " ");
            n.Go(.2);
            frames.Run(w, 96);
            if (i == 10 && otherCoach) n.Vm.Settings = n.Vm.Settings with { Coach = CoachId.Vanessa };
            Assert.True(In<JohnView>(w, "John").Typing);
            Assert.False(In<Grid>(w, "Watching").IsVisible);
        }
        take.Ends(Long);
        frames.Run(w, 1500);
        Assert.True(In<JohnView>(w, "John").Typing); // the other one is not done
        answer.Ends(Long);
        frames.Run(w, 2000);
        Assert.Equal((false, true, false), (In<JohnView>(w, "John").Typing, In<Grid>(w, "Watching").IsVisible, Runs(w)));
        Assert.Same(bt, Bubble(w, t));
        Assert.Same(ba, Bubble(w, a));
        Complete(w, n.Vm, t, a);
        w.Close();
    });

    /// <summary>In every single frame from the replay to the links under the finished take: at the end the newest line is in sight, scrolled back nothing moves.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task The_thread_holds_its_place_in_every_frame(bool atEnd) => Ui(frames =>
    {
        var n = Playing(older: 40);
        n.Vm.OpenPiles(); // more than one screen
        var w = Open(n.Vm);
        var thread = In<ScrollViewer>(w, "Thread");
        double End() => thread.Extent.Height - thread.Viewport.Height;
        if (!atEnd) { thread.Offset = new(0, End() - 300); Frames.Settle(w); }
        var (place, off, moved) = (thread.Offset.Y, 0d, 0d);
        void See() => (off, moved) = (Math.Max(off, Math.Abs(End() - thread.Offset.Y)), Math.Max(moved, Math.Abs(thread.Offset.Y - place)));
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        frames.Run(w, 800, See);
        var ai = Asked(n);
        frames.Run(w, 2600, See);
        var words = Long.Split(' ');
        for (var i = 1; i < words.Length; i++) { ai.Says(string.Join(' ', words[..i]) + " "); n.Go(.2); frames.Run(w, 80, See); }
        ai.Ends(Long);
        frames.Run(w, 2500, See);
        w.Close();
        if (atEnd) Assert.InRange(off, 0, 1); else Assert.InRange(moved, 0, .5);
    });

    /// <summary>The player scrolls up while words come; the next ones do not pull him back.</summary>
    [Fact]
    public Task Scrolling_up_while_words_come_holds() => Ui(frames =>
    {
        var n = Playing(older: 40);
        n.Vm.OpenPiles(); // more than one screen
        var w = Open(n.Vm);
        var thread = In<ScrollViewer>(w, "Thread");
        var ai = n.Ask();
        frames.Run(w, 300);
        ai.Says(string.Concat(Enumerable.Repeat(Long + " ", 4)));
        frames.Run(w, 200);
        thread.Offset = thread.Offset.WithY(thread.Offset.Y - 120);
        Frames.Settle(w);
        var place = thread.Offset.Y;
        frames.Run(w, 3000, () => Assert.Equal(place, thread.Offset.Y));
        w.Close();
    });

    /// <summary>Words that are there stay there while more come, in any script, and the end is complete. Nothing throws on a line break or half an emoji.</summary>
    [Theory]
    [InlineData("plain", "You were last back twice and then once more"), InlineData("hebrew", "שלום לך חבר יקר מאוד שלי היום בערב"), InlineData("arabic", "مرحبا بك يا صديقي العزيز في هذا المساء")]
    [InlineData("mixed", "Your mate שלום went for אחד the ball again tonight"), InlineData("emoji", "Nice 🚗💨 one 👨‍👩‍👧 you 🇵🇱 did it 🎉 well"), InlineData("lines", "One\ntwo\n\nthree\r\nfour five\tsix  seven eight")]
    public Task Words_that_are_there_stay_in_any_script(string what, string text) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        var ends = Enumerable.Range(1, text.Length - 1).Where(i => char.IsWhiteSpace(text[i]) && !char.IsWhiteSpace(text[i - 1])).ToList();
        var (ink, lost) = (0, "");
        foreach (var end in ends)
        {
            ai.Says(text[..end] + " ");
            n.Go(.3);
            frames.Run(w, 64);
            var now = Ink(Words(w, n.Answer));
            if (now < ink * .8) lost += $" {ink}->{now} at {end};";
            frames.Run(w, 1000);
            ink = Ink(Words(w, n.Answer));
            Assert.True(ink > 0, $"{what}: nothing is drawn at {end}");
            output.WriteLine($"{end}: {now} on the way, {ink} there");
            if (end == ends[ends.Count / 2]) ScreenshotTests.Keep(w, $"attack-script-{what}-half");
        }
        ai.Ends(text);
        frames.Run(w, 2000);
        Complete(w, n.Vm, n.Answer);
        ScreenshotTests.Keep(w, $"attack-script-{what}");
        w.Close();
        Assert.True(lost == "", $"{what}: words went away:{lost}");
    });

    /// <summary>While the rest of the line still comes, the words that are at their place look as they do in the end. The AI answers in the language of the
    /// question, so a line can have words from right to left.</summary>
    [Theory]
    [InlineData("plain", "Your mate went for the ball "), InlineData("hebrew", "Your mate שלום לך חבר went for the ball ")]
    public Task Words_at_their_place_look_final(string what, string start) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        var all = (start + "up to it in on at or so if").Split(' ');
        for (var i = 1; i <= 13; i++) // a local model, a word at a time
        {
            ai.Says(string.Join(' ', all[..i]) + " ");
            n.Go(.2);
            frames.Run(w, 128);
        }
        byte[] Start()
        {
            using var frame = Draw(Words(w, n.Answer));
            var size = new PixelSize(360, 48); // the first five words, or a little less
            var pixels = new byte[size.Width * size.Height * 4];
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { frame.CopyPixels(new PixelRect(default, size), pin.AddrOfPinnedObject(), pixels.Length, size.Width * 4); }
            finally { pin.Free(); }
            return pixels;
        }
        Assert.True(Words(w, n.Answer).Coming);
        ScreenshotTests.Keep(w, $"attack-place-{what}");
        var before = Start();
        ai.Ends(string.Join(' ', all));
        frames.Run(w, 6000);
        Assert.False(Words(w, n.Answer).Live);
        var off = Start().Zip(before).Count(p => Math.Abs(p.First - p.Second) > 40);
        w.Close();
        Assert.True(off < 50, $"{what}: {off} values of the first words change when the last word is in");
    });

    /// <summary>A long evening: bubbles that left the conversation are gone, with their timers and handlers.</summary>
    [Fact]
    public async Task Nothing_stays_of_a_bubble_that_left()
    {
        List<WeakReference> bubbles = [];
        MainWindow? w = null;
        Night? n = null;
        await Ui(frames =>
        {
            n = Playing();
            w = Open(n.Vm);
            for (var i = 0; i < 60; i++)
            {
                var ai = n.Ask($"Question {i}?");
                frames.Run(w, 96);
                Note(w, n, bubbles);
                ai.Ends("Yes. Or no, who knows.");
                if (i % 2 == 0) frames.Run(w, 1200); // the others are cut off by the next question
            }
            frames.Run(w, 5000);
            Assert.InRange(w.GetVisualDescendants().OfType<CoachBubble>().Count(), 10, 45);
            Assert.Equal(w.GetVisualDescendants().OfType<CoachBubble>().Count(), w.FindControl<TalkView>("TalkPane")!.Bubbles.Count);
            for (var i = 0; i < 60 && Runs(w); i++) frames.Run(w, 16); // his eyes can be on their way to the side
            Assert.False(Runs(w));
            var views = (System.Collections.IList)typeof(FrameClock).GetField("_views", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(FrameClock.Of(w))!;
            Assert.Empty(views);
            frames.Run(w, 3900);
        });
        for (var i = 0; i < 5; i++)
        {
            await Ui(frames => { w!.CaptureRenderedFrame()?.Dispose(); frames.Run(w!, 48); });
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
        var alive = bubbles.Count(b => b.IsAlive);
        output.WriteLine($"{alive} of {bubbles.Count} alive");
        Assert.InRange(alive, 0, 25); // 20 answers are in the conversation
        await Ui(_ => w!.Close());

        static void Note(Window w, Night n, List<WeakReference> to) => to.Add(new(Bubble(w, n.Answer)));
    }

    /// <summary>All words so far are in, and the AI is quiet: no timer, no frame, though he still writes. Only the keyboard moves.</summary>
    [Fact]
    public Task A_pause_of_the_model_draws_no_bubble() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        ai.Says("One two three ");
        frames.Run(w, 2000);
        var b = Bubble(w, n.Answer);
        var views = (System.Collections.IList)typeof(FrameClock).GetField("_views", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(FrameClock.Of(w))!;
        Assert.DoesNotContain(b, views.Cast<object>());
        w.CaptureRenderedFrame()?.Dispose();
        var draws = b.Art.Draws;
        frames.Run(w, 3000, () => { w.CaptureRenderedFrame()?.Dispose(); Assert.DoesNotContain(b, views.Cast<object>()); });
        Assert.Equal(draws, b.Art.Draws);
        w.Close();
    });

    /// <summary>A very long answer in one piece: how long the UI thread is busy in a frame.</summary>
    [Fact]
    public Task A_very_long_answer_comes_in() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        var text = string.Join(' ', Enumerable.Repeat(Long, 30));
        ai.Ends(text);
        List<double> each = [];
        var at = System.Diagnostics.Stopwatch.GetTimestamp();
        frames.Run(w, 9000, () =>
        {
            each.Add(System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds);
            at = System.Diagnostics.Stopwatch.GetTimestamp();
        });
        output.WriteLine($"{text.Split(' ').Length} words, frame median {each.Order().ElementAt(each.Count / 2):0.0} ms, in the first second {each.Take(60).Average():0.0} ms, max {each.Max():0.0} ms");
        Complete(w, n.Vm, n.Answer);
        w.Close();
    });

    /// <summary>The narrowest window: every stage is inside it.</summary>
    [Fact]
    public Task At_720_every_stage_fits() => Ui(frames =>
    {
        var n = Playing(older: 3);
        var w = Open(n.Vm, 720);
        void Fits(string stage)
        {
            ScreenshotTests.Keep(w, $"attack-720-{stage}");
            var thread = In<ScrollViewer>(w, "Thread");
            Assert.True(thread.Extent.Width <= thread.Viewport.Width + .5, stage);
            foreach (var b in w.GetVisualDescendants().OfType<CoachBubble>().Where(b => b.IsEffectivelyVisible))
                Assert.InRange(b.TranslatePoint(new(b.Bounds.Width, 0), w)!.Value.X, 0, 720 - 18);
        }
        frames.Run(w, 300); Fits("eyes");
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        frames.Run(w, 1000); Fits("replay");
        var ai = Asked(n);
        frames.Run(w, 2600); Fits("dots");
        ai.Says(Long + " ");
        for (var i = 0; i < 10; i++) { frames.Run(w, 100); Fits("words"); }
        ai.Ends(Long + " " + Long);
        frames.Run(w, 3000); Fits("done");
        n.Vm.DashboardOpen = true;
        frames.Run(w, 300);
        ScreenshotTests.Keep(w, "attack-720-dashboard");
        Assert.False(Runs(w));
        w.Close();
    });
}
