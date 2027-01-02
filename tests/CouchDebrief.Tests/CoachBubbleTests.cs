using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using static CouchDebrief.Tests.AskFixture;
using Night = CouchDebrief.Tests.StreamTalkTests.Night;

namespace CouchDebrief.Tests;

/// <summary>The time of the bubbles and the keyboard stands still until a test runs frames, 16 ms each.</summary>
sealed class Frames : IDisposable
{
    readonly FakeTime _time = new();
    readonly TimeProvider _before = FrameClock.Time;
    public Frames() => FrameClock.Time = _time;
    public void Dispose() => FrameClock.Time = _before;

    public void Run(Window w, double ms, Action? each = null)
    {
        Settle(w);
        for (double t = 0; t < ms; t += 16)
        {
            _time.Go(TimeSpan.FromMilliseconds(16));
            Dispatcher.UIThread.RunJobs();
            FrameClock.Of(w).Tick();
            Settle(w);
            each?.Invoke();
        }
    }

    /// <summary>As the app draws: one layout for a frame, and what is on screen is looked at before anything less urgent runs.</summary>
    public void Draw(Window w, double ms, Action each)
    {
        for (double t = 0; t < ms; t += 16)
        {
            _time.Go(TimeSpan.FromMilliseconds(16));
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            FrameClock.Of(w).Tick();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
            each();
            Dispatcher.UIThread.RunJobs();
        }
    }

    public static void Settle(Window w) { for (var i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }
}

/// <summary>The coach's newest bubble as it lives: his eyes during a match, the replay he watches, the dots with the keyboard, and his words coming in.
/// And what that may cost next to a running game.</summary>
[Collection(HeadlessUi.Name)]
public class CoachBubbleTests
{
    const string Long = "Not that I was counting, but you sat on empty a lot. If your mate's going, peel off and grab the corner boost on the way back. You'll get there second, sure, but with a full tank.";

    /// <summary>With animations on, as in the app, and John asleep to the frame clock: the game runs, or the window is not in front.</summary>
    static Task Ui(Action<Frames> body, bool motion = true) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var frames = new Frames();
        MainWindow.Motion = motion;
        try { body(frames); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static MainWindow Open(MainViewModel vm)
    {
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        w.Activate();
        Frames.Settle(w);
        return w;
    }

    static TalkView View(Window w) => w.FindControl<TalkView>("TalkPane")!;
    static JohnView John(Window w) => ScreenshotTests.HeaderJohn(w);
    static CoachBubble Bubble(Window w, TalkItem item) => w.GetVisualDescendants().OfType<CoachBubble>().Single(b => b.DataContext == item);
    static CoachBubble Eyes(Window w, MainViewModel vm) => Bubble(w, vm.Watch);
    static JohnWords Words(Window w, TalkItem item) => Bubble(w, item).GetVisualDescendants().OfType<JohnWords>().Single();
    static bool Runs(Window w) => FrameClock.Of(w).Running;
    static int Blurs(Visual v) => v.GetVisualDescendants().Count(c => c.Effect is not null);
    static CoachKeys? Keys(Window w) => John(w).GetVisualChildren().OfType<CoachKeys>().SingleOrDefault();

    /// <summary>During a game: one take, done; or a replay that is still being read.</summary>
    static Night Playing(bool reading = false)
    {
        var n = new Night();
        n.Takes[0].Ends("Zero missed shots, huh. Calculated, I s'pose.");
        if (!reading) return n;
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        return n;
    }

    /// <summary>The replay is read, and the AI is asked.</summary>
    static StreamTalkTests.Reply Asked(Night n)
    {
        var asked = n.Takes.Count;
        n.Read.SetResult();
        for (var i = 0; i < 2000 && n.Takes.Count == asked; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        return n.Takes[^1];
    }

    // ---- What the conversation says ----

    /// <summary>While Rocket League runs there is one pair of eyes at the bottom, and the last thing said keeps its verdict and links.</summary>
    [Fact]
    public Task One_pair_of_eyes_while_the_game_runs() => Ui(_ =>
    {
        var start = Vm(running: true, saved: false);
        start.GameRunning = true;
        Assert.Equal((TalkStage.Eyes, false), (Assert.IsType<TalkNow>(start.Newest()).Stage, start.Watches)); // his usual line has them

        var n = Playing();
        var take = Assert.IsType<TalkTake>(n.Vm.Newest());
        Assert.Equal((true, true, true, TalkStage.None), (n.Vm.Watches, take.Last, take.LinksBelow, take.Stage));
        Assert.Equal(n.Vm.Status, n.Vm.Watch.Note);

        var ai = n.Ask();
        Assert.Equal((false, TalkStage.Dots), (n.Vm.Watches, n.Answer.Stage)); // he is busy
        ai.Says("Twice ");
        Assert.Equal((false, TalkStage.Dots), (n.Vm.Watches, n.Answer.Stage));
        ai.Ends("Twice.");
        Assert.Equal((true, TalkStage.None), (n.Vm.Watches, n.Answer.Stage));

        n.Close();
        Assert.Equal((false, TalkStage.Dots), (n.Vm.Watches, n.Bubble<TalkSummary>().Stage));
        n.Sums[^1].Ends("One win.");
        Assert.False(n.Vm.Watches);
        Assert.All(n.Vm.Talk, t => Assert.Equal(TalkStage.None, t.Stage));
    });

    [Fact]
    public Task An_update_or_a_download_wins_over_the_eyes() => Ui(_ =>
    {
        var vm = Vm(saved: false);
        vm.GameRunning = true;
        Assert.Equal(TalkStage.Eyes, vm.Newest().Stage);
        vm.Update = UpdateStage.Available;
        Assert.True(vm.JohnUpdates);
        Assert.Equal((false, TalkStage.None), (vm.Watches, Assert.IsType<TalkNow>(vm.Newest()).Stage));

        var copilot = WithKey with { AiKeyProtected = "", UseCopilot = true, CopilotTokenProtected = "x" };
        var waits = Vm(running: true, settings: copilot, pump: () => Dispatcher.UIThread.RunJobs(), runtime: new CopilotRuntime { Stage = RuntimeStage.Downloading });
        Assert.True(waits.Newest().Downloads);
        Assert.False(waits.Watches);
    });

    /// <summary>Only a replay that is being read has the pitch.</summary>
    [Fact]
    public Task Each_wait_has_its_stage_and_its_text() => Ui(_ =>
    {
        var n = Playing(reading: true);
        var take = n.Bubble<TalkTake>();
        Assert.Equal((TalkStage.Replay, "John is watching the replay…", false, false), (take.Stage, take.Note, take.ShowsNote, n.Vm.Watches));
        var ai = Asked(n);
        Assert.Equal((TalkStage.Dots, "John is watching the replay…", false), (take.Stage, take.Note, take.ShowsNote));
        ai.Fails(TakeState.RateLimited);
        Assert.Equal((TalkStage.None, true), (take.Stage, take.ShowsNote)); // the countdown is text
        Assert.StartsWith("The AI says too many requests.", take.Note);
    });

    // ---- The stages on screen ----

    /// <summary>Every size from one stage to the next, frame by frame: no jump, and never past the new size.</summary>
    static void Smooth(List<Size> sizes, double step, string what)
    {
        for (var i = 1; i < sizes.Count; i++)
            Assert.True(Math.Abs(sizes[i].Width - sizes[i - 1].Width) <= step && Math.Abs(sizes[i].Height - sizes[i - 1].Height) <= step, $"{what}: {sizes[i - 1]} to {sizes[i]}");
        foreach (var of in (Func<Size, double>[])[s => s.Width, s => s.Height])
        {
            var all = sizes.Select(of).ToList();
            Assert.InRange(all.Max(), 0, Math.Max(all[0], all[^1]) + 1);
            Assert.InRange(all.Min(), Math.Min(all[0], all[^1]) - 3, double.MaxValue); // a line of text is a little lower than the dots
        }
    }

    [Fact]
    public Task Eyes_then_the_replay_then_dots_then_words() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        Assert.Equal((true, TalkStage.Eyes, true), (Eyes(w, n.Vm).IsEffectivelyVisible, Eyes(w, n.Vm).Stage, View(w).Classes.Contains("watches")));
        Assert.Equal(new Size(53, 26), Eyes(w, n.Vm).Bounds.Size);

        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        Frames.Settle(w);
        var take = n.Bubble<TalkTake>();
        var b = Bubble(w, take);
        Assert.False(Eyes(w, n.Vm).IsEffectivelyVisible); // they are in the take's bubble now
        List<Size> sizes = [b.Bounds.Size];
        void See() => sizes.Add(b.Bounds.Size);
        Assert.InRange(b.Bounds.Width, 53, 70);
        frames.Run(w, 800, See);
        Smooth(sizes, 9, "to the replay");
        Assert.Equal((TalkStage.Replay, 140d, false), (b.Stage, b.Bounds.Width, John(w).Typing));

        var ai = Asked(n);
        frames.Run(w, 800);
        Assert.Equal((TalkStage.Dots, TalkStage.Replay, false), (take.Stage, b.Stage, John(w).Typing)); // the pitch stays a moment, the AI is long asked
        frames.Run(w, 700);
        sizes = [b.Bounds.Size];
        frames.Run(w, 1200, See);
        Assert.Equal((TalkStage.Dots, true), (b.Stage, John(w).Typing));
        Assert.Equal(("notes", "watching"), (John(w).Reaction, John(w).Target)); // the keyboard is where his notepad was
        Smooth(sizes, 9, "to the dots");

        sizes = [b.Bounds.Size];
        ai.Says(Long + " ");
        frames.Run(w, 4000, () => { See(); if (b.Bounds.Width < 60) Assert.True(take.Typing); });
        Smooth(sizes, 60, "to the words"); // the first line opens in a quarter of a second
        Assert.Equal((Long, true, false), (Words(w, take).Text, John(w).Typing, take.ShowsMore)); // it could go on
        ai.Ends(Long);
        frames.Run(w, 200);
        Assert.Equal((false, true, true, false), (John(w).Typing, take.ShowsMore, Eyes(w, n.Vm).IsEffectivelyVisible, Words(w, take).Live));
        frames.Run(w, 400);
        Assert.False(Keys(w)!.IsVisible);
        w.Close();
    });

    /// <summary>The first words end the pitch at once, whatever is left of its time.</summary>
    [Fact]
    public Task Words_do_not_wait_for_the_pitch() => Ui(frames =>
    {
        var n = Playing(reading: true);
        var w = Open(n.Vm);
        frames.Run(w, 300);
        var ai = Asked(n);
        ai.Says("Call it ");
        frames.Run(w, 32);
        var b = Bubble(w, n.Bubble<TalkTake>());
        Assert.Equal((TalkStage.None, true, true), (b.Stage, John(w).Typing, Words(w, n.Bubble<TalkTake>()).Live));
        w.Close();
    });

    /// <summary>An answer and a summary go from the dots to the words like a take.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task An_answer_and_a_summary_are_written_the_same_way(bool answer) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = answer ? n.Ask() : n.Close();
        frames.Run(w, 300);
        TalkItem item = answer ? n.Answer : n.Bubble<TalkSummary>();
        Assert.Equal((TalkStage.Dots, true), (Bubble(w, item).Stage, John(w).Typing));
        ai.Ends("One. Two."); // in one piece
        frames.Run(w, 180);
        Assert.True(Words(w, item).Coming);
        Assert.InRange(Words(w, item).GetVisualChildren().Count(), 1, 2);
        Assert.DoesNotContain(Words(w, item).GetVisualAncestors().TakeWhile(v => v is not Border), v => v.ClipToBounds); // a word starts left of its place
        frames.Run(w, 1500);
        Assert.Equal((false, false), (Words(w, item).Live, John(w).Typing));
        w.Close();
    });

    // ---- The pace ----

    /// <summary>How many words are on their way or there, by the time that passed, for a model at this speed.</summary>
    [Theory, InlineData(7.5), InlineData(22.5), InlineData(112)]
    public Task Words_come_at_the_pace_of_the_model(double perSecond) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        var all = string.Join(' ', Enumerable.Range(0, 90).Select(i => $"w{i}"));
        var words = all.Split(' ');
        var text = Words(w, n.Answer);
        double t = 0, longest = 0;
        var blurs = 0;
        while (t < words.Length / perSecond * 1000)
        {
            var come = Math.Min(words.Length, 1 + (int)(t / 1000 * perSecond));
            ai.Says(string.Join(' ', words[..come]) + " ");
            n.Go(.2); t += 200;
            frames.Run(w, 200);
            longest = Math.Max(longest, text.Left);
            blurs = Math.Max(blurs, Blurs(text));
        }
        Assert.InRange(longest, 0, perSecond * .5 + 9); // half a second behind, not more
        Assert.InRange(blurs, 1, 21); // one for each frame of the 320 ms a word is blurred, never one for each word of the text
        ai.Ends(all);
        frames.Run(w, 2500);
        Assert.Equal((all, false, 0), (text.Text, text.Live, Blurs(w)));
        w.Close();
    });

    // ---- No word is ever lost ----

    /// <summary>The bubble of this item, without what is around it.</summary>
    static byte[] Pixels(Window w, TalkItem item)
    {
        Frames.Settle(w);
        var bubble = (Visual)Bubble(w, item).GetVisualParent()!;
        using var frame = new RenderTargetBitmap(PixelSize.FromSize(bubble.Bounds.Size, 2), new(192, 192));
        frame.Render(bubble);
        using var to = new MemoryStream();
        frame.Save(to, PngBitmapEncoderOptions.Default);
        return to.ToArray();
    }

    /// <summary>Whatever happens while words come in, the bubble then looks exactly like one that was never animated.</summary>
    [Theory]
    [InlineData("nothing"), InlineData("hidden"), InlineData("minimized"), InlineData("dashboard"), InlineData("resized"), InlineData("motion off"), InlineData("fails"), InlineData("game closes"), InlineData("another question")]
    public Task Whatever_comes_the_words_are_complete(string what) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        ai.Says(Long + " ");
        frames.Run(w, 400);
        var item = n.Answer;
        var text = Words(w, item);
        Assert.True(text.Coming);
        Assert.InRange(Blurs(w), 1, 21);
        void Ends()
        {
            Frames.Settle(w);
            Assert.Equal((false, 0, false), (text.Coming, Blurs(w), Runs(w)));
        }
        switch (what)
        {
            case "hidden": w.Hide(); Ends(); w.Show(); break;
            case "minimized": w.WindowState = WindowState.Minimized; Ends(); w.WindowState = WindowState.Normal; break;
            case "dashboard": n.Vm.DashboardOpen = true; Ends(); n.Vm.DashboardOpen = false; break;
            case "resized": w.Width = 720; break;
            case "motion off": MainWindow.Motion = false; frames.Run(w, 16); Ends(); break;
        }
        if (what == "fails") ai.Fails(TakeState.Failed); else ai.Ends(Long);
        if (what == "game closes") { n.Close(); n.Sums[^1].Ends("One win."); }
        if (what == "another question") n.Ask("And?").Ends("No.");
        frames.Run(w, 4000);
        text = Words(w, item); // another bubble can have moved this one to a control of its own
        Assert.Equal((Long, false, 0), (text.Text!.Normalize(), text.Live, Blurs(w)));
        var shown = Pixels(w, item);
        MainWindow.Motion = false;
        var plain = new MainWindow { DataContext = n.Vm, Width = w.Width, Height = 680 };
        plain.Show();
        Assert.Equal(Pixels(plain, item), shown);
        plain.Close();
        w.Close();
    });

    /// <summary>A word is whole as soon as it is clear, also one that reads from right to left, and comes from the side its reading starts on.</summary>
    [Theory]
    [InlineData("english", "Your mate went home ", false), InlineData("hebrew", "שלום לך חבר יקר ", true), InlineData("arabic", "مرحبا بك يا صديقي ", true)]
    [InlineData("hebrew in english", "שלום went for the ball ", true)]
    public Task A_word_on_its_way_is_whole_in_any_script(string what, string text, bool fromRight) => Ui(frames =>
    {
        // From the window's own frame: a RenderTargetBitmap leaves out the words on their way once others are at their place.
        static int Ink(Window w, Visual v)
        {
            using var frame = w.CaptureRenderedFrame()!;
            var at = new PixelRect(PixelPoint.FromPoint(v.TranslatePoint(default, w)!.Value, 1), PixelSize.FromSize(v.Bounds.Size, 1));
            var pixels = new byte[at.Width * at.Height * 4];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { frame.CopyPixels(at, pin.AddrOfPinnedObject(), pixels.Length, at.Width * 4); }
            finally { pin.Free(); }
            return pixels.Where((_, i) => i % 4 == 1).Count(g => g > 140); // paper on cushion
        }
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        frames.Run(w, 300);
        ai.Says(text[..(text.IndexOf(' ') + 1)]); // one word
        frames.Run(w, 16);
        var words = Words(w, n.Answer);
        var word = (Control)Assert.Single(words.GetVisualChildren());
        frames.Run(w, 176);
        Assert.Equal(fromRight, ((Avalonia.Media.TranslateTransform)word.RenderTransform!).X > 0);
        frames.Run(w, 400);
        Assert.Equal((1d, true), (word.Opacity, words.Coming)); // clear, and not at its place yet
        var ink = Ink(w, words);
        frames.Run(w, 1000);
        Assert.False(words.Coming);
        Assert.True(ink > Ink(w, words) * .95, $"{what}, one word: {ink} of {Ink(w, words)}");

        n.Go(.3);
        ai.Says(text); // and more of them in the same line
        frames.Run(w, 620);
        Assert.True(words.Coming);
        ink = Ink(w, words);
        frames.Run(w, 1000);
        Assert.True(ink > Ink(w, words) * .95, $"{what}: {ink} of {Ink(w, words)}");
        w.Close();
    });

    /// <summary>Asked again after it broke off: the old words go, the dots come back, and the new words come in from the first one on.</summary>
    [Fact]
    public Task Try_again_starts_over() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var ai = n.Ask();
        ai.Says("One two three ");
        frames.Run(w, 2000);
        ai.Fails(TakeState.Failed);
        frames.Run(w, 800);
        var b = Bubble(w, n.Answer);
        Assert.Equal((false, true), (John(w).Typing, n.Answer.ShowsNote));
        n.Vm.Press();
        frames.Run(w, 800);
        Assert.Equal((TalkStage.Dots, true, 40d), (b.Stage, John(w).Typing, b.Bounds.Width));
        n.Answers[^1].Ends("Four five six.");
        frames.Run(w, 200);
        Assert.InRange(b.Bounds.Width, 40, 100);
        frames.Run(w, 2000);
        Assert.False(Words(w, n.Answer).Live);
        w.Close();
    });

    /// <summary>What was said before the window opened is simply there, and so are the words of an answer that is half way; only what follows comes in.</summary>
    [Fact]
    public Task Only_new_words_come_in() => Ui(frames =>
    {
        var n = Playing();
        var ai = n.Ask();
        ai.Says("One two three ");
        var w = Open(n.Vm);
        Assert.False(Words(w, n.Bubble<TalkTake>()).Live);
        var text = Words(w, n.Answer);
        Assert.Equal((0, 0), (text.Left, text.GetVisualChildren().Count()));
        Assert.True(John(w).Typing);
        n.Go(.2);
        ai.Says("One two three four ");
        frames.Run(w, 200);
        Assert.Single(text.GetVisualChildren());
        w.Close();
    });

    // ---- Still pictures ----

    /// <summary>Animations off: each stage is a picture at its full size, the words are there at once, and no timer runs.</summary>
    [Fact]
    public Task With_animations_off_each_stage_is_a_still_picture() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        Assert.True(Eyes(w, n.Vm).IsEffectivelyVisible);
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        Frames.Settle(w);
        var b = Bubble(w, n.Bubble<TalkTake>());
        Assert.Equal((TalkStage.Replay, 140d, false), (b.Stage, b.Bounds.Width, Runs(w)));
        var ai = Asked(n);
        frames.Run(w, 2600); // the picture stays as long as the moving one
        Assert.Equal((TalkStage.Dots, true, false), (b.Stage, Keys(w)!.IsVisible, Runs(w)));
        ai.Says("Call it ");
        Frames.Settle(w);
        Assert.Equal((false, 0, false), (Words(w, n.Bubble<TalkTake>()).Live, Blurs(w), Runs(w)));
        ai.Ends("Call it.");
        Frames.Settle(w);
        Assert.Equal((false, true, false), (Keys(w)!.IsVisible, Eyes(w, n.Vm).IsEffectivelyVisible, Runs(w)));
        w.Close();
    }, motion: false);

    /// <summary>Out of sight nothing moves in any stage, and it goes on when it is back.</summary>
    [Theory]
    [InlineData("hidden", "eyes"), InlineData("minimized", "eyes"), InlineData("dashboard", "eyes")]
    [InlineData("hidden", "replay"), InlineData("minimized", "replay"), InlineData("dashboard", "replay")]
    [InlineData("hidden", "dots"), InlineData("minimized", "dots"), InlineData("dashboard", "dots")]
    public Task Out_of_sight_nothing_moves(string where, string stage) => Ui(frames =>
    {
        var n = Playing(reading: stage == "replay");
        var w = Open(n.Vm);
        if (stage == "dots") n.Ask();
        frames.Run(w, 1000);
        Assert.Equal(stage != "eyes", Runs(w));
        void Go(bool away)
        {
            if (where == "hidden") { if (away) w.Hide(); else w.Show(); }
            else if (where == "minimized") w.WindowState = away ? WindowState.Minimized : WindowState.Normal;
            else n.Vm.DashboardOpen = away;
            Frames.Settle(w);
        }
        Go(away: true);
        Assert.False(Runs(w));
        w.CaptureRenderedFrame()?.Dispose(); // the still picture
        var arts = w.GetVisualDescendants().OfType<BubbleArt>().ToList();
        var draws = arts.Sum(a => a.Draws);
        frames.Run(w, 9000, () => Assert.False(Runs(w)));
        Assert.Equal(draws, arts.Sum(a => a.Draws));
        Go(away: false);
        draws = arts.Sum(a => a.Draws);
        var ran = 0;
        frames.Run(w, 5000, () => { w.CaptureRenderedFrame()?.Dispose(); ran += Runs(w) ? 1 : 0; });
        Assert.True(ran > 15 && arts.Sum(a => a.Draws) > draws + 15, $"{ran} frames");
        w.Close();
    });

    /// <summary>The keyboard stopped in the middle of its fade is a whole still picture, and its keys go on when it is back.</summary>
    [Theory, InlineData("hidden"), InlineData("minimized"), InlineData("dashboard")]
    public Task A_keyboard_stopped_half_way_is_whole(string where) => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        n.Ask();
        frames.Run(w, 64);
        var keys = Keys(w)!;
        Assert.InRange(keys.Opacity, .01, .99);
        void Go(bool away)
        {
            if (where == "hidden") { if (away) w.Hide(); else w.Show(); }
            else if (where == "minimized") w.WindowState = away ? WindowState.Minimized : WindowState.Normal;
            else n.Vm.DashboardOpen = away;
            Frames.Settle(w);
        }
        Go(away: true);
        Assert.Equal((true, 1d), (keys.IsVisible, keys.Opacity));
        Go(away: false);
        var draws = keys.Draws;
        frames.Run(w, 3600, () => w.CaptureRenderedFrame()?.Dispose());
        Assert.True(keys.Draws > draws + 50, $"{keys.Draws - draws} draws");
        w.Close();
    });

    // ---- What it costs while the game runs ----

    /// <summary>Two minutes of a match: every 4 seconds the eyes move for less than half a second. In between no timer runs and nothing is drawn.</summary>
    [Fact]
    public Task Between_two_looks_nothing_is_drawn() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        frames.Run(w, 1000);
        w.CaptureRenderedFrame()?.Dispose();
        var art = Eyes(w, n.Vm).Art;
        int running = 0, all = 0, looks = 0;
        var before = false;
        frames.Run(w, 120_000, () =>
        {
            var draws = art.Draws;
            w.CaptureRenderedFrame()?.Dispose();
            var runs = Runs(w);
            if (!runs && !before) Assert.Equal(draws, art.Draws);
            if (runs && !before) looks++;
            (running, all, before) = (running + (runs ? 1 : 0), all + 1, runs);
        });
        Assert.InRange(looks, 28, 30);
        Assert.InRange((double)running / all, .02, .1);
        w.Close();
    });

    /// <summary>When all words are in, every timer of the window stops and no effect is left. Between two presses the keyboard is not drawn, and the coach never.</summary>
    [Fact]
    public Task Nothing_runs_when_nothing_moves() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        var john = John(w).Frame;
        var ai = n.Ask();
        frames.Run(w, 1000);
        var (draws, ticks) = (Keys(w)!.Draws, 0);
        frames.Run(w, 3600, () => { ticks++; w.CaptureRenderedFrame()?.Dispose(); });
        Assert.InRange(Keys(w)!.Draws - draws, 50, ticks * 3 / 4);
        Assert.Same(john, John(w).Frame);
        ai.Ends(Long);
        frames.Run(w, 4000);
        Assert.Equal((false, 0), (Runs(w), Blurs(w)));
        Assert.Empty(Words(w, n.Answer).GetVisualChildren());
        w.Close();
    });

    /// <summary>The game is in front and the window on a second monitor: bubble and keyboard move there too, and he does not show his pause mark while he writes.</summary>
    [Fact]
    public Task Behind_the_game_he_writes_too() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        CoachRestingScreenshotTests.Away(w);
        Assert.True(John(w).Resting);
        var ai = n.Ask();
        frames.Run(w, 1000);
        Assert.Equal((false, true, true, false), (w.IsActive, Runs(w), Keys(w)!.IsVisible, John(w).Resting));
        ai.Ends("Twice.");
        frames.Run(w, 200);
        Assert.InRange(Blurs(w), 1, 2);
        frames.Run(w, 2000);
        Assert.Equal((false, false, true), (w.IsActive, Runs(w), John(w).Resting));
        w.Close();
    });

    // ---- A screen reader ----

    [Fact]
    public Task A_screen_reader_gets_each_stage_as_text() => Ui(frames =>
    {
        var n = Playing();
        var w = Open(n.Vm);
        static (string, AutomationControlType, AutomationLiveSetting) Heard(Control c)
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(c);
            return (peer.GetName(), peer.GetAutomationControlType(), peer.GetLiveSetting());
        }
        Assert.Equal((n.Vm.Status, AutomationControlType.Text, AutomationLiveSetting.Off), Heard(Eyes(w, n.Vm).Art));
        n.Read = new();
        _ = n.Vm.OnReplaySaved("-20");
        Frames.Settle(w);
        var b = Bubble(w, n.Bubble<TalkTake>());
        Assert.Equal(("John is watching the replay…", AutomationControlType.Text, AutomationLiveSetting.Polite), Heard(b.Art));
        var ai = Asked(n);
        frames.Run(w, 3200);
        Assert.Equal((TalkStage.Dots, "John is watching the replay…"), (b.Stage, Heard(b.Art).Item1));
        var text = Words(w, n.Bubble<TalkTake>());
        ai.Ends("Call it. Every time.");
        frames.Run(w, 48); // complete for a screen reader, also while the words still come in
        Assert.True(text.Coming);
        Assert.Equal(("Call it. Every time.", AutomationControlType.Text, AutomationLiveSetting.Polite), Heard(text));
        frames.Run(w, 2000);
        Assert.False(b.Art.IsVisible);
        w.Close();
    });

    // ---- Pictures, to hold against the approved page ----

    static MainViewModel Shown(CoachId coach, bool start = false)
    {
        var vm = Vm(running: true, saved: !start, settings: WithKey with { Coach = coach }, pump: () => Dispatcher.UIThread.RunJobs(), take: "One win.");
        vm.GameRunning = true;
        return vm;
    }

    [Fact]
    public Task The_stages_render() => Ui(frames =>
    {
        var vm = Shown(CoachId.Yuki, start: true);
        var w = Open(vm);
        frames.Run(w, 4400);
        ScreenshotTests.Keep(w, "bubble-02-eyes-with-the-usual-line");
        w.Close();

        vm = Shown(CoachId.Yuki);
        TaskCompletionSource<RocketLeague.RocketLeagueMetrics?> read = new();
        StreamTalkTests.Reply? ai = null;
        vm = new MainViewModel(vm.Settings)
        {
            History = vm.History, HistoryRead = true, Clock = () => Now, Debriefs = vm.Debriefs, GameRunning = true,
            Analyze = (path, _) => path == "0" ? Task.FromResult<RocketLeague.RocketLeagueMetrics?>(Tonight[1]) : read.Task,
            AskCoach = (g, f, ct) => g == Tonight[1] ? Task.FromResult("Zero missed shots, huh. Calculated, I s'pose.") : (ai = new(f, ct)).Task,
        };
        vm.Refresh();
        var saving = vm.OnReplaySaved("0");
        while (!saving.IsCompleted) Dispatcher.UIThread.RunJobs();
        w = Open(vm);
        frames.Run(w, 4400);
        ScreenshotTests.Keep(w, "bubble-01-eyes-under-a-take");
        _ = vm.OnReplaySaved("1");
        frames.Run(w, 240);
        ScreenshotTests.Keep(w, "bubble-03a-widening");
        frames.Run(w, 2760);
        ScreenshotTests.Keep(w, "bubble-03-replay");
        read.SetResult(Tonight[2]);
        for (var i = 0; i < 2000 && ai is null; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(1); }
        frames.Run(w, 1200);
        ScreenshotTests.Keep(w, "bubble-04-dots-and-keyboard");
        ai!.Ends(Long);
        frames.Run(w, 240);
        ScreenshotTests.Keep(w, "bubble-05a-first-words");
        frames.Run(w, 300);
        ScreenshotTests.Keep(w, "bubble-05-words-half-way");
        frames.Run(w, 3500);
        ScreenshotTests.Keep(w, "bubble-06-finished");
        w.Close();
    });

    /// <summary>The keyboard is on the lap of each coach, in the thread and as large as in the greeting, and inside the window.</summary>
    [Theory]
    [InlineData(CoachId.John), InlineData(CoachId.Marzipan), InlineData(CoachId.Jason), InlineData(CoachId.Vanessa), InlineData(CoachId.Yuki), InlineData(CoachId.Tm8)]
    public Task The_keyboard_sits_on_every_coach(CoachId coach) => Ui(frames =>
    {
        var vm = Shown(coach);
        vm.AskQuestion = (_, _, _, _) => new TaskCompletionSource<string>().Task;
        var w = Open(vm);
        vm.Question = GoalsAgainst;
        vm.SendQuestionCommand.Execute(null);
        frames.Run(w, 1000);
        Assert.True(Keys(w)!.IsEffectivelyVisible);
        Assert.Equal(John(w).Bounds.Size, Keys(w)!.Bounds.Size);
        var name = coach.ToString().ToLowerInvariant();
        ScreenshotTests.Keep(w, $"keyboard-{name}");
        w.Close();

        var hello = Shown(coach, start: true);
        w = Open(hello);
        John(w).Typing = true;
        frames.Run(w, 1000);
        Assert.Equal(240, Keys(w)!.Bounds.Width);
        ScreenshotTests.Keep(w, $"keyboard-greeting-{name}");
        w.Close();
    });
}
