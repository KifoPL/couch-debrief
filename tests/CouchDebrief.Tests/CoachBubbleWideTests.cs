using System.Globalization;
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
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.AskFixture;
using Night = CouchDebrief.Tests.StreamTalkTests.Night;

namespace CouchDebrief.Tests;

/// <summary>The coach's newest bubble where the conversation stands beside the dashboard, and while the window goes from one layout to the other.</summary>
[Collection(HeadlessUi.Name)]
public class CoachBubbleWideTests
{
    const string Long = "Not that I was counting, but you sat on empty a lot. If your mate's going, peel off and grab the corner boost on the way back. You'll get there second, sure, but with a full tank.";

    static Task Ui(Action<Frames> body) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var frames = new Frames();
        MainWindow.Motion = true;
        try { body(frames); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static MainWindow Open(MainViewModel vm, double width, double height = 760)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        w.Activate();
        Frames.Settle(w);
        return w;
    }

    static TalkView View(Window w) => w.FindControl<TalkView>("TalkPane")!;
    static JohnView John(Window w) => View(w).FindControl<JohnView>("John")!;
    static CoachKeys? Keys(Window w) => John(w).GetVisualChildren().OfType<CoachKeys>().SingleOrDefault();
    static List<CoachBubble> Seen(Window w) => [.. w.GetVisualDescendants().OfType<CoachBubble>().Where(b => b.IsEffectivelyVisible)];
    static CoachBubble Bubble(Window w, TalkItem item) => w.GetVisualDescendants().OfType<CoachBubble>().Single(b => b.DataContext == item);
    static JohnWords Words(Window w, TalkItem item) => Bubble(w, item).GetVisualDescendants().OfType<JohnWords>().Single();
    static int Draws(Window w) => w.GetVisualDescendants().OfType<BubbleArt>().Sum(a => a.Draws);
    static bool Runs(Window w) => FrameClock.Of(w).Running;

    static StreamTalkTests.Reply Asked(Night n)
    {
        var asked = n.Takes.Count;
        n.Read.SetResult();
        for (var i = 0; i < 2000 && n.Takes.Count == asked; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        return n.Takes[^1];
    }

    /// <summary>A game runs, one take is there, and the coach is in this stage of the next one.</summary>
    static (Night Night, StreamTalkTests.Reply? Ai) At(string stage, Frames frames, Func<Night, Window> open, out Window w)
    {
        var n = new Night();
        n.Takes[0].Ends("Zero missed shots, huh. Calculated, I s'pose.");
        w = open(n);
        frames.Run(w, 300);
        if (stage == "eyes") return (n, null);
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        frames.Run(w, 1000);
        if (stage == "replay") return (n, null);
        var ai = Asked(n);
        frames.Run(w, 2600);
        if (stage == "dots") return (n, ai);
        ai.Says(Long + " ");
        frames.Run(w, 400);
        return (n, ai);
    }

    static byte[] Png(Window w, TalkItem item)
    {
        Frames.Settle(w);
        var bubble = (Visual)Bubble(w, item).GetVisualParent()!;
        using var frame = new RenderTargetBitmap(PixelSize.FromSize(bubble.Bounds.Size, 2), new(192, 192));
        frame.Render(bubble);
        using var to = new MemoryStream();
        frame.Save(to, PngBitmapEncoderOptions.Default);
        return to.ToArray();
    }

    /// <summary>Beside the dashboard the conversation is in sight, whichever view one column would show. It stands still only when it is really not there.</summary>
    [Theory]
    [InlineData("eyes", 1024), InlineData("replay", 1024), InlineData("dots", 1024), InlineData("words", 1024)]
    [InlineData("eyes", 2560), InlineData("replay", 2560), InlineData("dots", 2560), InlineData("words", 2560)]
    public Task Beside_the_dashboard_it_moves(string stage, double width) => Ui(frames =>
    {
        var (n, ai) = At(stage, frames, n => { n.Vm.DashboardOpen = true; return Open(n.Vm, width); }, out var w);
        Assert.True(n.Vm.SideBySide && n.Vm.DashboardOpen && View(w).IsEffectivelyVisible);
        void Moves()
        {
            if (stage == "words")
            {
                var words = Words(w, n.Bubble<TalkTake>());
                Assert.True(words.Coming && Runs(w));
                return;
            }
            var (draws, ran) = (Draws(w), 0);
            frames.Run(w, 4500, () => { w.CaptureRenderedFrame()?.Dispose(); ran += Runs(w) ? 1 : 0; });
            Assert.True(ran > 15 && Draws(w) > draws + 10, $"{ran} frames, {Draws(w) - draws} draws");
        }
        Moves();

        n.Vm.Settings = n.Vm.Settings with { OneColumn = true }; // one column, and the dashboard is the open view
        Frames.Settle(w);
        Assert.Equal((false, false), (View(w).IsEffectivelyVisible, Runs(w)));
        var still = Draws(w);
        frames.Run(w, 5000, () => Assert.False(Runs(w)));
        Assert.Equal(still, Draws(w));

        n.Vm.Settings = n.Vm.Settings with { OneColumn = false };
        Frames.Settle(w);
        if (stage == "words") { n.Go(0.2); ai!.Says(Long + " And again, and again. "); }
        frames.Run(w, 48);
        Moves();
        w.Close();
    });

    /// <summary>The window goes across the point where the layout changes, or the layout is changed in Settings, in any stage: one bubble lives, no word is lost,
    /// nobody stays at the keyboard, and the bubble then looks like one that was never anywhere else.</summary>
    [Theory, MemberData(nameof(Ways))]
    public Task The_layout_changes_under_way(string stage, string how) => Ui(frames =>
    {
        var oneColumn = how == "switched on";
        var (n, ai) = At(stage, frames, n =>
        {
            if (oneColumn) n.Vm.Settings = n.Vm.Settings with { OneColumn = true };
            if (how == "wider from the dashboard") n.Vm.DashboardOpen = true;
            return Open(n.Vm, how.StartsWith("wider", StringComparison.Ordinal) ? 960 : 1440);
        }, out var w);
        void One(string when)
        {
            if (!View(w).IsEffectivelyVisible) return;
            var alive = Seen(w).Where(b => b.Stage != TalkStage.None).ToList();
            Assert.True(alive.Count <= 1, $"{when}: {alive.Count} drawings");
            Assert.True(alive.Count(b => b.Stage == TalkStage.Eyes) == (n.Vm.Watches && !John(w).Typing ? 1 : 0), $"{when}: eyes");
            foreach (var b in Seen(w)) Assert.True(b.TranslatePoint(new(b.Bounds.Width, 0), View(w))!.Value.X <= View(w).Bounds.Width - 12 - 18 + .5, $"{when}: a bubble sticks out");
        }
        void To(double width) { w.Width = width; Frames.Settle(w); One($"{width}"); frames.Run(w, 48, () => One($"{width}")); }
        switch (how)
        {
            case "narrower": To(960); break;
            case "wider" or "wider from the dashboard": To(1440); break;
            case "back and forth": foreach (var width in (double[])[1024, 1023, 1030, 1000, 1024, 1023, 1100]) To(width); break;
            case "switched off" or "switched on": n.Vm.Settings = n.Vm.Settings with { OneColumn = !oneColumn }; frames.Run(w, 48, () => One(how)); break;
        }
        Assert.Equal(how is "narrower" or "switched off" ? 168 : Math.Clamp(John(w).Width, 105, 240), John(w).Width);
        if (stage is "dots" or "words") Assert.Equal((true, true, John(w).Bounds.Size), (John(w).Typing, Keys(w)!.IsEffectivelyVisible, Keys(w)!.Bounds.Size)); // as large as he is now

        if (stage != "eyes")
        {
            ai ??= Asked(n);
            ai.Ends(Long);
            frames.Run(w, 6000, () => One("words"));
            var take = n.Bubble<TalkTake>();
            Assert.Equal((Long, false), (Words(w, take).Text!.Normalize(), Words(w, take).Live));
            Assert.Equal((false, false), (John(w).Typing, Keys(w)?.IsVisible ?? false));
        }
        else frames.Run(w, 5000, () => One("eyes"));
        Assert.Equal(1, Seen(w).Count(b => b.Stage == TalkStage.Eyes)); // the match goes on
        Assert.DoesNotContain(w.GetVisualDescendants(), v => v.Effect is not null);

        var items = n.Vm.Talk.OfType<TalkTake>().ToList();
        var shown = items.Select(i => Png(w, i)).ToList();
        MainWindow.Motion = false;
        var plain = Open(n.Vm, w.Width);
        for (var i = 0; i < items.Count; i++) Assert.Equal(Png(plain, items[i]), shown[i]);
        plain.Close();
        w.Close();
    });

    public static IEnumerable<object[]> Ways =>
        from stage in (string[])["eyes", "replay", "dots", "words"]
        from how in (string[])["narrower", "wider", "wider from the dashboard", "back and forth", "switched off", "switched on"]
        select new object[] { stage, how };

    /// <summary>In the narrowest pane beside the dashboard (460 px) and in a large window: each stage is inside the pane, and the dashboard keeps its place.</summary>
    [Theory, InlineData(1024, 720), InlineData(2560, 1300)]
    public Task Every_stage_fits_beside_the_dashboard(double width, double height) => Ui(frames =>
    {
        TaskCompletionSource<RocketLeagueMetrics?> read = new();
        StreamTalkTests.Reply? ai = null;
        var vm = new MainViewModel(WithKey)
        {
            History = Vm(saved: false).History, HistoryRead = true, Clock = () => Now, Debriefs = new InMemoryDebriefStore(),
            Analyze = (path, _) => path == "2" ? read.Task : Task.FromResult<RocketLeagueMetrics?>(Tonight[int.Parse(path, CultureInfo.InvariantCulture)]),
            AskCoach = (g, f, ct) => g == Tonight[2] ? (ai = new(f, ct)).Task : Task.FromResult("Zero missed shots, huh. Calculated, I s'pose."),
        };
        vm.Refresh();
        vm.GameRunning = true;
        for (var i = 0; i < 2; i++)
        {
            var saving = vm.OnReplaySaved($"{i}");
            while (!saving.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Yield(); }
        }
        var w = Open(vm, width, height);
        var board = w.FindControl<ScrollViewer>("Scroll")!;
        var at = board.Bounds;
        void Fits(string stage)
        {
            var thread = View(w).FindControl<ScrollViewer>("Thread")!;
            Assert.True(thread.Extent.Width <= thread.Viewport.Width + .5, stage);
            foreach (var b in Seen(w)) Assert.InRange(b.TranslatePoint(new(b.Bounds.Width, 0), w)!.Value.X, 0, at.Left - 18);
            Assert.Equal(at, board.Bounds);
            ScreenshotTests.Keep(w, $"wide-{width}-{stage}");
        }
        frames.Run(w, 4400); Fits("1-eyes");
        _ = vm.OnReplaySaved("2");
        frames.Run(w, 1400); Fits("2-replay");
        read.SetResult(Tonight[2]);
        for (var i = 0; i < 2000 && ai is null; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        frames.Run(w, 2400); Fits("3-dots");
        ai!.Ends(Long);
        frames.Run(w, 560); Fits("4-words");
        frames.Run(w, 4000); Fits("5-finished");
        w.Close();
    });
}
