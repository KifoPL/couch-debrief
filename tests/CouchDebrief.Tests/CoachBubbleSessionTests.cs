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
using Reply = CouchDebrief.Tests.StreamTalkTests.Reply;

namespace CouchDebrief.Tests;

/// <summary>The coach's newest bubble when a new session folds the one before: it stays while he is at it, goes into its pile whole, and only one bubble
/// is ever alive. And what is being read holds its place in every frame of the growth, in one column and beside the dashboard.</summary>
[Collection(HeadlessUi.Name)]
public class CoachBubbleSessionTests
{
    const string Long = "Not that I was counting, but you sat on empty a lot. If your mate's going, peel off and grab the corner boost on the way back. You'll get there second, sure, but with a full tank.";
    const double Column = 960, Beside = 1440;

    static Task Ui(Action<Frames> body) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var frames = new Frames();
        MainWindow.Motion = true;
        try { body(frames); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>Two sessions of one night. A replay is read when <see cref="Parse"/> says so, and each reply comes from the test.</summary>
    sealed class Evening
    {
        public readonly FakeTime Time = new();
        public readonly List<Reply> Asked = [], Sums = [];
        readonly Dictionary<string, TaskCompletionSource<RocketLeagueMetrics?>> _files = [];
        public DateTime Clock = Now.AddMinutes(-60), Started = Now.AddMinutes(-60);
        public readonly MainViewModel Vm;

        public Evening()
        {
            static T Add<T>(List<T> list, T item) { list.Add(item); return item; }
            Vm = new MainViewModel(WithKey)
            {
                Time = Time, Clock = () => Clock, GameStartedAt = () => Started, History = GameHistory.InMemory(), HistoryRead = true, Debriefs = new InMemoryDebriefStore(), GameRunning = true,
                Analyze = (path, _) => _files[path].Task, AskCoach = (_, f, ct) => Add(Asked, new(f, ct)).Task, AskSession = (_, f, ct) => Add(Sums, new(f, ct)).Task,
            };
            Vm.Refresh();
        }

        /// <summary>A match of this minute is saved; he watches it.</summary>
        public void Save(int minute)
        {
            Clock = Now.AddMinutes(minute + 1);
            _files[$"{minute}"] = new();
            _ = Vm.OnReplaySaved($"{minute}");
            Dispatcher.UIThread.RunJobs();
        }
        public Reply Parse(int minute)
        {
            var before = Asked.Count;
            _files[$"{minute}"].SetResult(Game(Now.AddMinutes(minute), true, "2-1"));
            for (var i = 0; i < 2000 && Asked.Count == before; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
            return Asked[^1];
        }
        public void Close(int minute) { Clock = Now.AddMinutes(minute); Vm.GameRunning = false; Dispatcher.UIThread.RunJobs(); }
        public void Start(int minute) { Clock = Started = Now.AddMinutes(minute); Vm.GameRunning = true; Dispatcher.UIThread.RunJobs(); }
        public void Go(double seconds) { Time.Go(TimeSpan.FromSeconds(seconds), () => Dispatcher.UIThread.RunJobs()); Dispatcher.UIThread.RunJobs(); }
        public TalkTake Take => Vm.Talk.OfType<TalkTake>().Last();
    }

    static MainWindow Open(MainViewModel vm, double width, double height = 760)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        w.Activate();
        Frames.Settle(w);
        Assert.Equal(width >= 1024, vm.SideBySide);
        return w;
    }

    static TalkView View(Window w) => w.FindControl<TalkView>("TalkPane")!;
    static ScrollViewer Thread_(Window w) => View(w).FindControl<ScrollViewer>("Thread")!;
    static JohnView John(Window w) => View(w).FindControl<JohnView>("John")!;
    static bool Keyboard(Window w) => John(w).GetVisualChildren().OfType<CoachKeys>().Any(k => k.IsVisible);
    static List<CoachBubble> Seen(Window w) => [.. w.GetVisualDescendants().OfType<CoachBubble>().Where(b => b.IsEffectivelyVisible)];
    static CoachBubble Bubble(Window w, TalkItem item) => Seen(w).Single(b => b.DataContext == item);
    static JohnWords Words(Window w, TalkItem item) => Bubble(w, item).GetVisualDescendants().OfType<JohnWords>().Single();
    static bool Runs(Window w) => FrameClock.Of(w).Running;

    /// <summary>At most one drawing in the whole conversation, and the keyboard only for the bubble he works on.</summary>
    static void One(Window w, string when)
    {
        var alive = Seen(w).Where(b => b.Stage != TalkStage.None).ToList();
        Assert.True(alive.Count <= 1, $"{when}: {string.Join(", ", alive.Select(b => b.Stage))}");
        Assert.DoesNotContain(alive, b => b.DataContext is TalkItem { Old: true });
        if (Seen(w).Find(b => b.Live) is { } live) Assert.True(John(w).Typing == live.Typing, $"{when}: the keyboard is not for the newest one");
    }

    /// <summary>No bubble on the frame clock (John himself moves again once the game is closed), no keyboard, no blur, no word on its way.</summary>
    static void Quiet(Window w, string when)
    {
        Assert.True(!FrameClock.Of(w).Moving.Any(m => m is CoachBubble or CoachKeys), $"{when}: the clock runs for a bubble");
        Assert.True(!John(w).Typing && !Keyboard(w), $"{when}: he is at the keyboard");
        Assert.DoesNotContain(w.GetVisualDescendants(), v => v.Effect is not null);
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<JohnWords>(), t => t.Live);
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

    /// <summary>The bubble looks like the one in a window that never moved.</summary>
    static void Complete(Window w, MainViewModel vm, TalkItem item)
    {
        var shown = Png(w, item);
        MainWindow.Motion = false;
        var plain = Open(vm, w.Width, w.Height);
        Assert.Equal(Png(plain, item), shown);
        plain.Close();
        MainWindow.Motion = true;
    }

    public static IEnumerable<object[]> Stages => from stage in (string[])["eyes", "replay", "dots", "words", "last words"] from width in (double[])[Column, Beside] select new object[] { stage, width };

    /// <summary>The next session starts while he is in this stage. What he works on stays until the new session's first bubble comes, then it goes into its
    /// pile in the middle of a movement; the words that still come arrive in there, and the open pile has the finished bubble.</summary>
    [Theory, MemberData(nameof(Stages))]
    public Task A_new_session_starts_under_way(string stage, double width) => Ui(frames =>
    {
        var e = new Evening();
        e.Save(-50);
        var w = Open(e.Vm, width);
        void Run(double ms, string when) => frames.Run(w, ms, () => One(w, when));
        void Shot(string name) { Frames.Settle(w); ScreenshotTests.Keep(w, $"sessions-{(width > 1000 ? "beside" : "column")}-{stage.Replace(' ', '-')}-{name}"); }

        Reply? ai = null;
        Run(1000, "replay");
        if (stage != "replay") { ai = e.Parse(-50); Run(2600, "dots"); }
        if (stage is "words" or "last words") { ai!.Says(Long[..120]); Run(400, "words"); }
        if (stage is "eyes" or "last words") ai!.Ends(Long);
        Run(stage == "eyes" ? 5000 : 48, stage);
        var old = e.Take;
        if (stage == "eyes") Assert.True(e.Vm.Watches);

        e.Close(-40);
        Run(64, "closed");
        e.Start(-39);
        Run(300, "started");
        var folds = stage == "eyes"; // nothing was left to write
        Assert.Equal(!folds, e.Vm.Talk.Contains(old));
        Assert.Equal(folds ? 1 : 0, e.Vm.Talk.OfType<TalkSession>().Count());
        if (stage is "replay" or "dots") Assert.Equal(stage == "replay" ? TalkStage.Replay : TalkStage.Dots, Bubble(w, old).Stage);
        if (stage is "dots" or "words") Assert.True(John(w).Typing && Keyboard(w));
        if (folds) Assert.Single(Seen(w), b => b.Stage == TalkStage.Eyes);
        Shot("1-next-session");

        if (stage is "dots" or "words") { e.Go(.3); ai!.Says(Long[..150]); Run(48, "more words"); Assert.True(Runs(w)); } // it folds in the middle of these
        e.Save(-30);
        Frames.Settle(w);
        One(w, "folded");
        Assert.DoesNotContain(old, e.Vm.Talk);
        Assert.Single(e.Vm.Talk.OfType<TalkSession>());
        Assert.Equal(TalkStage.Replay, Assert.Single(Seen(w), b => b.Stage != TalkStage.None).Stage);
        Assert.False(John(w).Typing || old.Typing);
        Run(1000, "the next replay");
        Assert.False(Keyboard(w));
        Shot("2-folded");

        // The rest comes inside the pile, and the next take is written under it.
        if (stage == "replay") ai = e.Parse(-50);
        ai!.Ends(Long);
        Assert.Equal((Long, true, TalkStage.None), (old.Text, old.Ready, old.Stage));
        var next = e.Parse(-30);
        next.Ends("Call it before you go.");
        Run(4500, "the next take");
        Assert.Equal(TalkStage.Eyes, Assert.Single(Seen(w), b => b.Stage != TalkStage.None).Stage);

        e.Close(-20);
        foreach (var s in e.Sums) s.Ends("Two wins.");
        Run(4000, "closed again");
        Quiet(w, "closed again");

        var pile = e.Vm.Talk.OfType<TalkSession>().Single();
        for (var i = 0; i < 3; i++)
        {
            e.Vm.ToggleSessionCommand.Execute(pile);
            Frames.Settle(w);
            Assert.True(old.Old);
            Assert.Equal((Long, false), (Words(w, old).Text!.Normalize(), Words(w, old).Live));
            Quiet(w, "unfolded");
            if (i == 0) { Shot("3-unfolded"); Complete(w, e.Vm, old); }
            frames.Run(w, 200, () => Quiet(w, "open"));
            e.Vm.ToggleSessionCommand.Execute(pile);
            frames.Run(w, 200, () => Quiet(w, "folded again"));
        }
        w.Close();
    });

    /// <summary>The pile is opened while its take is still being written: there it has his line and then plain words, all of them. The new session's bubble is the one that lives.</summary>
    [Theory, InlineData(Column), InlineData(Beside)]
    public Task A_pile_opened_while_its_take_is_written_stands_still(double width) => Ui(frames =>
    {
        var e = new Evening();
        e.Save(-50);
        var w = Open(e.Vm, width);
        var ai = e.Parse(-50);
        frames.Run(w, 2600);
        var old = e.Take;
        e.Close(-40);
        e.Start(-39);
        e.Save(-30);
        frames.Run(w, 1000);
        var pile = e.Vm.Talk.OfType<TalkSession>().Single();
        e.Vm.ToggleSessionCommand.Execute(pile);
        Frames.Settle(w);
        One(w, "opened");
        Assert.Equal((TalkStage.None, true, false), (Bubble(w, old).Stage, old.ShowsNote, John(w).Typing));
        ScreenshotTests.Keep(w, $"sessions-{(width > 1000 ? "beside" : "column")}-open-while-written");

        ai.Says(Long[..120]);
        for (var i = 1; i <= 4; i++)
        {
            frames.Run(w, 48, () => { One(w, "written in the pile"); Assert.False(Words(w, old).Live); });
            e.Vm.ToggleSessionCommand.Execute(pile);
            frames.Run(w, 48, () => One(w, "folded again"));
            e.Go(.25); ai.Says(Long[..(120 + 10 * i)]);
            e.Vm.ToggleSessionCommand.Execute(pile);
            Frames.Settle(w);
        }
        ai.Ends(Long);
        e.Parse(-30).Ends("Call it.");
        frames.Run(w, 5000, () => One(w, "the next take"));
        Assert.Equal(Long, Words(w, old).Text!.Normalize());
        Complete(w, e.Vm, old);
        w.Close();
    });

    /// <summary>Two replays saved one after the other: the newest has the drawing, the one above it has his line, and its words still come in one after another.</summary>
    [Theory, InlineData(Column), InlineData(Beside)]
    public Task Two_bubbles_at_once_have_one_drawing(double width) => Ui(frames =>
    {
        var e = new Evening();
        e.Save(-50);
        var w = Open(e.Vm, width);
        var first = e.Parse(-50);
        frames.Run(w, 2600, () => One(w, "the first"));
        var (above, typed) = (e.Take, John(w).Typing);
        Assert.True(typed);
        e.Save(-40);
        frames.Run(w, 1000, () => One(w, "the second"));
        Assert.Equal((TalkStage.None, true, TalkStage.Replay, false), (above.Stage, above.ShowsNote, e.Take.Stage, John(w).Typing));
        ScreenshotTests.Keep(w, $"sessions-{(width > 1000 ? "beside" : "column")}-two-at-once");
        first.Says(Long[..120]);
        frames.Run(w, 200, () => One(w, "words above"));
        Assert.True(Words(w, above).Coming);
        Assert.False(John(w).Typing);
        first.Ends(Long);
        frames.Run(w, 3000, () => One(w, "the rest above"));
        Complete(w, e.Vm, above);
        var second = e.Parse(-40);
        frames.Run(w, 2600, () => One(w, "dots below"));
        Assert.True(John(w).Typing && Keyboard(w));
        second.Ends("Call it.");
        frames.Run(w, 4000, () => One(w, "done"));
        Assert.False(John(w).Typing || Keyboard(w));
        w.Close();
    });

    /// <summary>Every frame from the match to the finished take, and on into the next session: at the end the newest line is in sight; scrolled back, what is
    /// read stays on its pixel, also close to the end, where the eyes, the pitch and the dots get smaller right under it.</summary>
    [Theory]
    [InlineData(Column, 0), InlineData(Column, 12), InlineData(Column, 40), InlineData(Column, 300)]
    [InlineData(Beside, 0), InlineData(Beside, 12), InlineData(Beside, 40), InlineData(Beside, 300)]
    public Task The_place_holds_in_every_frame(double width, double back) => Ui(frames =>
    {
        var e = new Evening();
        for (var i = 0; i < 8; i++) { e.Save(-58 + i); e.Parse(-58 + i).Ends(Long); }
        var w = Open(e.Vm, width, 720);
        frames.Run(w, 600);
        var thread = Thread_(w);
        if (back > 0) { thread.Offset = thread.Offset.WithY(thread.Offset.Y - back); Frames.Settle(w); }
        Control Item(TalkItem t) => View(w).FindControl<ItemsControl>("Items")!.ContainerFromItem(t)!;
        double Y(TalkItem t) => Item(t).TranslatePoint(default, w)!.Value.Y;
        var top = thread.TranslatePoint(default, w)!.Value.Y;
        var reading = e.Vm.Talk.OfType<TalkTake>().First(t => Y(t) >= top);
        var place = Y(reading);
        var worst = 0d;
        void See(string when)
        {
            var off = back > 0 ? Math.Abs(Y(reading) - place) : Math.Abs(thread.Extent.Height - thread.Viewport.Height - thread.Offset.Y);
            Assert.True(off <= 1, $"{when}: {off:0.0} px");
            worst = Math.Max(worst, off);
        }
        void Run(double ms, string when) => frames.Draw(w, ms, () => See(when));

        Run(4500, "eyes");
        e.Save(-45); Run(1000, "replay");
        var ai = e.Parse(-45); Run(2600, "dots");
        for (var i = 20; i < Long.Length; i += 20) { e.Go(.25); ai.Says(Long[..i]); Run(80, "words"); }
        ai.Ends(Long); Run(2500, "the last words");
        e.Save(-44); Run(1000, "another replay");
        ai = e.Parse(-44); Run(2600, "its dots");
        ai.Says("Call it "); Run(200, "its words");
        e.Close(-42); Run(300, "closed");
        ai.Ends("Call it before you go."); Run(2500, "its last words");
        foreach (var s in e.Sums) { s.Says("Two wins, and "); Run(300, "summary"); s.Ends("Two wins, and both by a goal."); }
        Run(2500, "the whole summary");
        w.Close();
    });

    /// <summary>Scrolled back a little, the room that holds the place is not a way to scroll past the newest line, and a taller window shows the thread, not that room.</summary>
    [Theory, InlineData("down"), InlineData("up"), InlineData("taller")]
    public Task The_held_room_goes(string how) => Ui(frames =>
    {
        var e = new Evening();
        for (var i = 0; i < 8; i++) { e.Save(-58 + i); e.Parse(-58 + i).Ends(Long); }
        var w = Open(e.Vm, Column, 720);
        frames.Run(w, 600);
        var thread = Thread_(w);
        var lines = View(w).FindControl<StackPanel>("Lines")!;
        e.Save(-40);
        frames.Run(w, 1000);
        thread.Offset = thread.Offset.WithY(thread.Offset.Y - 12);
        Frames.Settle(w);
        e.Parse(-40);
        frames.Run(w, 2600); // the dots are not as tall as the pitch
        Assert.InRange(lines.Margin.Bottom, 1, 100);
        switch (how)
        {
            case "down": w.MouseWheel(thread.TranslatePoint(new(100, 200), w)!.Value, new(0, -1)); break;
            case "up": thread.Offset = thread.Offset.WithY(Math.Max(0, thread.Offset.Y - 200)); break;
            case "taller": w.Height += 60; break;
        }
        frames.Run(w, 48);
        Assert.Equal(0, lines.Margin.Bottom);
        if (how == "down") Assert.Equal(thread.Extent.Height - thread.Viewport.Height, thread.Offset.Y, 1.0);
        w.Close();
    });
}
