using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Controls;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>John's animation: the clip data, the state machine that plays it, his state in the view model, and the header view.</summary>
[Collection(HeadlessUi.Name)]
public class JohnTests
{
    // ---- the clip data ----

    [Fact]
    public void Every_easing_starts_at_0_and_ends_at_1()
    {
        foreach (var (name, ease) in Ease.ByName)
        {
            Assert.True(Math.Abs(ease(0)) < 1e-9, name);
            Assert.True(Math.Abs(ease(1) - 1) < 1e-9, name);
        }
        Assert.True(Ease.ByName["back"](.8) > 1); // overshoot
    }

    [Fact]
    public void All_his_clips_load_with_their_segments()
    {
        Assert.Equal(["idle-sit", "idle-sleep", "idle-doze-to-sleep", "idle-cursor-follow", "watching", "notes", "roast-gentle", "proud", "loss"],
            JohnClips.Of(CoachId.John).All.Keys);
        Assert.Equal(4000, JohnClips.Of(CoachId.John).Get("idle-sleep").Duration);
        Assert.Equal(new Segments(1250, 1250, 6300, 6300), JohnClips.Of(CoachId.John).Get("watching").Segments);
        Assert.Equal("pen", JohnClips.Of(CoachId.John).Get("notes").Attach!["handR"]);
        Assert.Null(JohnClips.Of(CoachId.John).Get("idle-sit").Segments);
    }

    /// <summary>At every key time of every unlayered track the pose is exactly the key's value, as clips.json says.</summary>
    [Fact]
    public void A_frame_at_a_key_time_is_that_key()
    {
        var checkedKeys = 0;
        foreach (var clip in JohnClips.Of(CoachId.John).All.Values)
            foreach (var (channel, (keys, adds)) in clip.Tracks)
            {
                if (keys is null || adds.Length > 0) continue;
                foreach (var k in keys.Where(k => k.T >= 0 && k.T < clip.Duration && keys.Count(o => o.T == k.T) == 1))
                {
                    Assert.Equal(k.V, clip.Eval(k.T)[channel], (a, b) => Math.Abs(a - b) < 1e-9);
                    checkedKeys++;
                }
            }
        Assert.True(checkedKeys > 500, $"{checkedKeys} keys");
    }

    [Fact]
    public void Between_keys_the_value_follows_the_ease_and_layers_add_up()
    {
        var watching = JohnClips.Of(CoachId.John).Get("watching");
        // body.rot: [780, -2.5, out] → [1250, 6, io3]
        var u = (1000 - 780) / 470.0;
        Assert.Equal(-2.5 + 8.5 * Ease.ByName["io3"](u), watching.Eval(1000).S("body.rot"), 9);
        // before the first key the first value holds, after the last the last
        Assert.Equal(0, watching.Eval(100).S("body.rot"));
        Assert.Equal(0, watching.Eval(7900).S("body.rot"), 9);

        // body.sq in idle-sit is its own track plus the breath layer
        var sit = JohnClips.Of(CoachId.John).Get("idle-sit");
        var (keys, adds) = sit.Tracks["body.sq"];
        var t = 2500.0;
        Assert.Equal(Clip.Sample(keys!, t)[0] + adds.Sum(a => Clip.Sample(a, t)[0]), sit.Eval(t).S("body.sq"), 12);
        Assert.NotEqual(Clip.Sample(keys!, t)[0], sit.Eval(t).S("body.sq"));

        // channels without a track rest at the defaults; time wraps around the clip
        Assert.Equal([168, 590, -8, 0], sit.Eval(10)["pad"]);
        Assert.Equal(sit.Eval(1234)["look"], sit.Eval(8000 + 1234)["look"]);
    }

    [Fact]
    public void The_springs_are_deterministic_and_the_loops_close()
    {
        var a = ClipPlayback.At(CoachId.John, "proud", 1400);
        var b = ClipPlayback.At(CoachId.John, "proud", 1400);
        Assert.Equal(a.Springs.SelectMany(p => p), b.Springs.SelectMany(p => p));
        // the cable tip trails the jump: off its rigid spot mid-air
        var rest = JohnRig.Targets(a.Pose, 0, default)[0];
        Assert.True(Math.Abs(a.Springs[0][1] - rest[1]) > 5);

        var sleep = new ClipPlayback(JohnClips.Of(CoachId.John).Get("idle-sleep"));
        var start = sleep.Frame(4000 * 3);
        var lap = sleep.Frame(4000 * 4);
        Assert.Equal(start.Springs[0][1], lap.Springs[0][1], 1);
    }

    // ---- the state machine ----

    const double Dt = JohnSim.Dt;

    static void Run(JohnDirector d, double ms)
    {
        for (var t = 0.0; t < ms; t += Dt) d.Advance(Dt);
    }

    [Fact]
    public void Idle_john_sits_and_the_days_off_mood_starts_him_asleep()
    {
        var d = new JohnDirector(CoachId.John, null, asleep: false);
        Assert.Equal((JohnDirector.Act.Sit, "idle-sit"), (d.Now, d.Clip.Name));
        Assert.True(d.FollowsCursor);
        Run(d, 9000);
        Assert.Equal(JohnDirector.Act.Sit, d.Now); // idle-sit loops
        Assert.InRange(d.T, 900, 1100);

        var asleep = new JohnDirector(CoachId.John, null, asleep: true);
        Assert.Equal((JohnDirector.Act.Sleep, "idle-sleep"), (asleep.Now, asleep.Clip.Name));
        Assert.False(asleep.FollowsCursor); // his eyes do not follow while asleep
    }

    [Fact]
    public void A_reaction_plays_in_then_loops_while_it_lasts_then_plays_out_to_idle()
    {
        var d = new JohnDirector(CoachId.John, null, false) { Target = "watching" };
        d.Advance(Dt);
        Assert.Equal((JohnDirector.Act.In, "watching"), (d.Now, d.Clip.Name));
        Assert.True(d.T < 20); // from the start of the clip, after idle
        Assert.False(d.FollowsCursor);

        Run(d, 1300);
        Assert.Equal(JohnDirector.Act.Loop, d.Now);
        Run(d, 20_000); // the game runs on: the loop segment repeats
        Assert.Equal(JohnDirector.Act.Loop, d.Now);
        Assert.InRange(d.T, 1250, 6300);

        d.Target = null; // the game closed
        d.Advance(Dt);
        Assert.Equal(JohnDirector.Act.Out, d.Now);
        Assert.InRange(d.T, 6300, 6320);
        Run(d, 1600);
        Assert.Equal(JohnDirector.Act.Out, d.Now);
        Run(d, 200);
        Assert.Equal((JohnDirector.Act.Sit, "idle-sit"), (d.Now, d.Clip.Name));
    }

    [Fact]
    public void A_new_reaction_cuts_straight_into_its_in_and_only_idle_gets_the_out()
    {
        var d = new JohnDirector(CoachId.John, "watching", false);
        Run(d, 3000);
        d.Target = "notes"; // a replay landed mid-game
        d.Advance(Dt);
        Assert.Equal((JohnDirector.Act.In, "notes"), (d.Now, d.Clip.Name)); // no watching out first: the pad comes up at once
        Assert.True(d.T < 20);
        Assert.True(JohnClips.Of(CoachId.John).Get("notes").Eval(900)["pad"][3] > 1); // the pad is up 0.9 s in

        Run(d, 3000);
        d.Target = "roast-gentle"; // the take is in
        d.Advance(Dt);
        Assert.Equal((JohnDirector.Act.In, "roast-gentle"), (d.Now, d.Clip.Name));

        d.Target = null; // back to idle: now the out plays
        Run(d, 500);
        Assert.Equal((JohnDirector.Act.Out, "roast-gentle"), (d.Now, d.Clip.Name));
        d.Target = "notes"; // a reaction during the out cuts in too
        d.Advance(Dt);
        Assert.Equal((JohnDirector.Act.In, "notes"), (d.Now, d.Clip.Name));
    }

    [Fact]
    public void Where_a_clip_jumps_the_pose_blends_instead_of_popping()
    {
        var d = new JohnDirector(CoachId.John, "watching", false);
        Run(d, 6290); // just before the loop wraps from 6300 back to 1250
        var before = d.Current().S("body.x");
        Run(d, 3 * Dt);
        Assert.True(d.T < 1300);
        var cut = JohnClips.Of(CoachId.John).Get("watching").Eval(d.T).S("body.x");
        var after = d.Current().S("body.x");
        Assert.True(Math.Abs(after - before) < Math.Abs(cut - before) / 2, $"before {before}, after {after}, cut {cut}");
        Run(d, JohnDirector.BlendMs);
        Assert.Equal(JohnClips.Of(CoachId.John).Get("watching").Eval(d.T).S("body.x"), d.Current().S("body.x"), 9);
    }

    [Fact]
    public void After_a_long_stretch_he_dozes_off_sleeps_and_wakes_with_a_start()
    {
        var d = new JohnDirector(CoachId.John, null, false);
        Run(d, JohnDirector.DozeAfter.TotalMilliseconds - 1000);
        d.Poke(); // someone moved the cursor: the stretch starts over
        Run(d, 2000);
        Assert.Equal(JohnDirector.Act.Sit, d.Now);
        Run(d, JohnDirector.DozeAfter.TotalMilliseconds);
        Assert.Equal((JohnDirector.Act.Doze, "idle-doze-to-sleep"), (d.Now, d.Clip.Name));
        Assert.False(d.FollowsCursor);
        Run(d, 4800);
        Assert.Equal((JohnDirector.Act.Sleep, "idle-sleep"), (d.Now, d.Clip.Name));
        Run(d, 60_000);
        Assert.Equal(JohnDirector.Act.Sleep, d.Now);

        d.Wake(); // the cursor went over him
        Assert.Equal((JohnDirector.Act.Wake, "idle-cursor-follow"), (d.Now, d.Clip.Name));
        Assert.True(d.FollowsCursor);
        Run(d, 700);
        Assert.Equal(JohnDirector.Act.Sit, d.Now);

        var game = new JohnDirector(CoachId.John, null, asleep: true) { Target = "watching" }; // the game starts while he sleeps
        d = game;
        d.Advance(Dt);
        Assert.Equal(JohnDirector.Act.Wake, d.Now);
        Run(d, 700);
        Assert.Equal((JohnDirector.Act.In, "watching"), (d.Now, d.Clip.Name));
    }

    [Theory]
    [InlineData("watching", 1250)]
    [InlineData("notes", 1250)]
    [InlineData("roast-gentle", 1500)]
    [InlineData("proud", 1800)]
    public void With_motion_off_john_holds_the_reactions_loop_start(string clip, double loopStart)
    {
        var held = JohnDirector.Held(CoachId.John, clip, false);
        var c = JohnClips.Of(CoachId.John).Get(clip);
        foreach (var ch in held.Channels) Assert.Equal(c.Eval(loopStart)[ch], held[ch]);
        Assert.Equal(JohnClips.Of(CoachId.John).Get("idle-sit").Eval(0)["lids"], JohnDirector.Held(CoachId.John, null, false)["lids"]);
        Assert.Equal(JohnClips.Of(CoachId.John).Get("idle-sleep").Eval(0)["lids"], JohnDirector.Held(CoachId.John, null, true)["lids"]);
    }

    // ---- his state in the view model ----

    static readonly DateTime Now = new(2026, 12, 17, 20, 24, 0);
    static readonly Settings WithKey = new() { AiModel = "some/model", AiKeyProtected = "x" };

    static (MainViewModel Vm, TaskCompletionSource<RocketLeagueMetrics?> Read, TaskCompletionSource<string> Answer) Vm(
        Settings? settings = null, bool win = false, Func<DateTime>? clock = null)
    {
        var read = new TaskCompletionSource<RocketLeagueMetrics?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new MainViewModel(settings ?? WithKey)
        {
            Clock = clock ?? (() => Now),
            Analyze = (_, _) => read.Task,
            AskCoach = (_, _, _) => answer.Task,
            TakeTimeout = TimeSpan.FromSeconds(30),
        };
        vm.Refresh();
        return (vm, read, answer);
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(5);
        Assert.True(done());
    }

    [Theory]
    [InlineData(false, "loss", "unimpressed")]
    [InlineData(true, "win", "proud")]
    public async Task John_goes_idle_watching_notes_roasting_and_back(bool win, string roast, string trayPose)
    {
        var now = Now;
        var (vm, read, answer) = Vm(WithKey, win, () => now);
        Assert.Equal((JohnState.Idle, null), (vm.JohnState, vm.JohnReaction));

        vm.GameRunning = true;
        Assert.Equal((JohnState.Watching, "watching"), (vm.JohnState, vm.JohnReaction));

        var saving = vm.OnReplaySaved("a.replay");
        Assert.Equal((JohnState.Notes, "notes", "notes"), (vm.JohnState, vm.JohnReaction, vm.HeroPose)); // at once, before it is read
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), win, dc: 4));
        await Until(() => vm.Latest!.TakeState == TakeState.Pending);
        Assert.False(vm.Latest!.Reading);
        Assert.Equal(JohnState.Notes, vm.JohnState); // still taking notes while the AI thinks

        answer.SetResult("Four double commits.");
        await saving;
        Assert.Equal((JohnState.Roasting, roast, trayPose), (vm.JohnState, vm.JohnReaction, vm.HeroPose));

        now = Now.AddMinutes(45); // the take is no longer news
        vm.Refresh();
        Assert.Equal((JohnState.Watching, "watching"), (vm.JohnState, vm.JohnReaction));
    }

    [Fact]
    public async Task John_never_passes_through_another_state_between_reading_and_waiting()
    {
        var (vm, read, answer) = Vm();
        vm.GameRunning = true;
        var states = new List<JohnState>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.JohnState)) states.Add(vm.JohnState); };
        var saving = vm.OnReplaySaved("a.replay");
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), false, dc: 4));
        await Until(() => vm.Latest!.TakeState == TakeState.Pending);
        answer.SetResult("ok");
        await saving;
        Assert.DoesNotContain(JohnState.Watching, states);
        Assert.Equal(JohnState.Roasting, states[^1]);
    }

    [Theory]
    [InlineData(TakeState.BadKey)]
    [InlineData(TakeState.Failed)]
    public async Task An_error_takes_john_out_of_his_notes(TakeState error)
    {
        var (vm, read, answer) = Vm();
        vm.GameRunning = true;
        var saving = vm.OnReplaySaved("a.replay");
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), false, dc: 4));
        await Until(() => vm.Latest!.TakeState == TakeState.Pending);
        answer.SetException(error == TakeState.BadKey ? new CoachTakeException(TakeState.BadKey) : new HttpRequestException());
        await saving;
        Assert.Equal(error, vm.Latest!.TakeState);
        Assert.Equal((JohnState.Watching, "watching"), (vm.JohnState, vm.JohnReaction));
    }

    [Fact]
    public async Task A_replay_read_after_the_game_closed_says_he_is_taking_notes()
    {
        var (vm, read, answer) = Vm();
        Assert.False(vm.GameRunning);
        var saving = vm.OnReplaySaved("a.replay");
        Assert.Equal(JohnState.Notes, vm.JohnState);
        Assert.Equal("John is taking notes.", vm.HeroNote); // was "John is on the couch until Rocket League starts."
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), false, dc: 4));
        await Until(() => vm.Latest!.TakeState == TakeState.Pending);
        Assert.Equal("John is taking notes.", vm.Status);
        Assert.Equal("John is watching the replay…", vm.HeroNote);
        answer.SetResult("ok");
        await saving;
        Assert.Equal("John is on the couch until Rocket League starts.", vm.Status);
    }

    [Fact]
    public async Task No_key_or_a_replay_without_you_ends_the_notes_too()
    {
        var (vm, read, _) = Vm(new Settings());
        var saving = vm.OnReplaySaved("a.replay");
        Assert.Equal(JohnState.Notes, vm.JohnState);
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), false, dc: 4));
        await saving;
        Assert.Equal(TakeState.NoKey, vm.Latest!.TakeState);
        Assert.Equal(JohnState.Idle, vm.JohnState);

        var (missing, read2, _) = Vm();
        var saving2 = missing.OnReplaySaved("b.replay");
        read2.SetResult(null);
        await saving2;
        Assert.Equal(JohnState.Idle, missing.JohnState);

        var (broken, read3, _) = Vm();
        var saving3 = broken.OnReplaySaved("c.replay");
        read3.SetException(new InvalidDataException());
        await saving3;
        Assert.Equal(JohnState.Idle, broken.JohnState);
    }

    // ---- the header view ----

    /// <summary>Brings a window to the front, as clicking it would.</summary>
    static void Front(Window w)
    {
        w.Activate();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Another app (the game) comes to the front: the headless window has no public way to lose focus.</summary>
    internal static void Away(Window w)
    {
        var deactivated = typeof(Avalonia.Platform.IWindowBaseImpl).GetProperty("Deactivated")!;
        ((Action)deactivated.GetValue(w.PlatformImpl)!).Invoke();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsActive);
    }

    static MainViewModel Watching(bool gameRunning = true)
    {
        var vm = new MainViewModel(WithKey) { Clock = () => Now, GameRunning = gameRunning };
        vm.Refresh();
        return vm;
    }

    [Fact]
    public Task Johns_timer_runs_only_while_the_window_is_shown_and_in_front() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = Watching(gameRunning: false); // with the game: StillInGameTests
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        var john = ScreenshotTests.HeaderJohn(w);
        Assert.False(john.Animating); // not shown yet
        w.Show();
        Assert.False(john.Animating); // shown behind another window: the headless window starts inactive
        Front(w);
        Assert.True(john.Animating);

        w.WindowState = WindowState.Minimized;
        Assert.False(john.Animating);
        w.WindowState = WindowState.Normal;
        Front(w);
        Assert.True(john.Animating);

        w.Hide(); // closed to the tray
        Assert.False(john.Animating);
        w.Show();
        Front(w);
        Assert.True(john.Animating);
        w.Close();
        Assert.False(john.Animating);
    }, CancellationToken.None);

    [Fact]
    public Task The_header_follows_johns_state_while_playing() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(WithKey) { Clock = () => Now };
        vm.Refresh();
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        Front(w);
        var john = ScreenshotTests.HeaderJohn(w);
        Assert.True(vm.JohnAsleep); // no games for days
        Assert.Equal(JohnDirector.Act.Sleep, john.Director!.Now);
        vm.Update = UpdateStage.Downloading; // a running game holds him still, see StillInGameTests
        Assert.Equal("watching", john.Director.Target);
        john.Advance(200);
        Assert.Equal(JohnDirector.Act.Wake, john.Director.Now); // he wakes up first
        john.Advance(800);
        Assert.Equal((JohnDirector.Act.In, "watching"), (john.Director.Now, john.Director.Clip.Name));
        vm.Settings = vm.Settings with { Coach = CoachId.Yuki };
        Assert.Equal(CoachId.Yuki, john.Coach);
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task Idle_his_eyes_follow_the_cursor_then_drift_back_and_asleep_a_hover_wakes_him() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(WithKey) { Clock = () => Now, History = DashboardFixture.HistoryWithPast(Now) };
        vm.Refresh();
        Assert.False(vm.JohnAsleep);
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        w.Show();
        var john = ScreenshotTests.HeaderJohn(w);
        var origin = john.TranslatePoint(default, w)!.Value;

        // Only this test moves his time, from the start of his idle loop: real ticks could put the checks below in the middle of a glance of his own.
        w.MouseMove(new Avalonia.Point(900, origin.Y + 40)); // the window is in front now, so he moves
        FrameClock.Of(w).Remove(john);
        john.Advance(john.Director!.Clip.Duration - john.Director.T);
        Assert.True(john.Director.T < 2 * JohnSim.Dt || john.Director.T > john.Director.Clip.Duration - 2 * JohnSim.Dt);

        w.MouseMove(new Avalonia.Point(900, origin.Y + 40)); // far to his right
        john.Advance(600);
        Assert.True(john.Frame!.Tracking);
        Assert.InRange(john.Frame.Springs[4][0], 18, 24); // the right cap pinned toward the rim, right
        Assert.InRange(john.Frame.Springs[3][0], 18, 24);

        john.Advance(1000 + 550 + 1500); // the cursor stopped: back to his own looks
        Assert.False(john.Frame.Tracking);

        w.MouseMove(new Avalonia.Point(origin.X + 84, origin.Y + 40)); // between his eyes
        john.Advance(600);
        Assert.True(john.Frame.Springs[3][0] > john.Frame.Springs[4][0] + 10); // cross-eyed: left cap right, right cap left

        john.Advance(JohnDirector.DozeAfter.TotalMilliseconds + 5000); // nobody around: he dozes off and sleeps
        Assert.Equal(JohnDirector.Act.Sleep, john.Director!.Now);
        w.MouseMove(new Avalonia.Point(900, origin.Y + 40)); // moving elsewhere neither wakes him nor moves his eyes
        john.Advance(300);
        Assert.Equal(JohnDirector.Act.Sleep, john.Director.Now);
        Assert.False(john.Frame.Tracking);

        w.MouseMove(new Avalonia.Point(origin.X + 84, origin.Y + 60)); // over him
        john.Advance(50);
        Assert.Equal(JohnDirector.Act.Wake, john.Director.Now);
        john.Advance(700);
        Assert.Equal(JohnDirector.Act.Sit, john.Director.Now);
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task With_motion_off_john_holds_still_and_never_starts_a_timer() => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = Watching();
            var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
            w.Show();
            Front(w);
            var john = ScreenshotTests.HeaderJohn(w);
            Assert.False(john.Animating);
            Assert.False(john.Resting); // in front: the held pose, not the resting still
            Assert.Null(john.Director);
            var first = w.CaptureRenderedFrame();
            john.Advance(2000); // nothing to step
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var second = w.CaptureRenderedFrame();
            Assert.Equal(Pixels(first!), Pixels(second!));
            vm.GameRunning = false; // a state change snaps to the new held pose
            Assert.False(john.Animating);
            Away(w); // in the background it rests, motion or not
            Assert.True(john.Resting);
            Assert.Same(JohnRest.Frame(CoachId.John), john.Frame);
            Front(w);
            Assert.False(john.Resting);
            Assert.Null(john.Director);
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    public static TheoryData<CoachId> Coaches => [.. Enum.GetValues<CoachId>()];

    /// <summary>Issue #61: in the background (inactive, minimised, hidden) he holds one resting still, so the app reads as paused,
    /// not frozen; a state change while away keeps it and never starts the timer; back in front the current state plays.</summary>
    [Theory]
    [MemberData(nameof(Coaches))]
    public Task In_the_background_the_coach_rests_and_in_front_plays_again(CoachId coach) => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = new MainViewModel(WithKey with { Coach = coach }) { Clock = () => Now, History = DashboardFixture.HistoryWithPast(Now) };
        vm.Refresh();
        var w = new MainWindow { DataContext = vm, Width = 960, Height = 680 };
        var john = ScreenshotTests.HeaderJohn(w);
        w.Show(); // the headless window starts inactive
        void Rests()
        {
            Assert.True(john.Resting);
            Assert.False(john.Animating);
            Assert.Null(john.Director);
            Assert.Same(JohnRest.Frame(coach), john.Frame); // built once, never rebuilt while away
        }
        Rests();
        Assert.Equal(coach, john.Coach);

        Front(w);
        Assert.False(john.Resting);
        Assert.True(john.Animating);
        Assert.Null(john.Director!.Target);

        Away(w);
        Rests();
        byte[] Sprite()
        {
            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(168, 126));
            bmp.Render(john);
            return Pixels(bmp);
        }
        var away = Sprite();
        vm.GameRunning = true; // a game starts while he rests
        Rests();
        Assert.Equal("watching", john.Reaction);
        john.Advance(2000); // nothing to step
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(away, Sprite()); // the same still: the conversation moved on, he did not
        var other = coach == CoachId.Yuki ? CoachId.John : CoachId.Yuki;
        vm.Settings = vm.Settings with { Coach = other }; // a new coach applies to the still
        Assert.Same(JohnRest.Frame(other), john.Frame);
        Assert.False(john.Animating);
        Assert.NotEqual(away, Sprite());
        vm.Settings = vm.Settings with { Coach = coach };
        Rests();

        Front(w);
        Assert.False(john.Resting);
        Assert.False(john.Animating); // in front he shows what he does, but still, until the game closes
        Assert.NotSame(JohnRest.Frame(coach), john.Frame);
        vm.GameRunning = false;
        Assert.True(john.Animating);

        w.WindowState = WindowState.Minimized;
        Rests();
        w.WindowState = WindowState.Normal;
        Front(w);
        Assert.True(john.Animating);
        w.Hide(); // closed to the tray
        Rests();
        w.Show();
        Front(w);
        Assert.False(john.Resting);
        Assert.True(john.Animating);
        w.Close();
        Assert.False(john.Animating);
    }, CancellationToken.None);

    static readonly string RestArt = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Fixtures/john-resting"));

    /// <summary>The resting still, full 512 frame at 256 px on the light background, as the artist's PNGs.</summary>
    static SkiaSharp.SKBitmap RenderRest(CoachId coach)
    {
        using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(256, 256));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#FFF9F2")), new Rect(0, 0, 256, 256));
            using (ctx.PushTransform(Matrix.CreateScale(.5, .5)))
            {
                JohnRig.Draw(ctx, JohnRest.Frame(coach), CoachLook.Of(coach));
                JohnRest.DrawPause(ctx);
            }
        }
        using var ms = new MemoryStream();
        rtb.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        ms.Position = 0;
        return SkiaSharp.SKBitmap.Decode(ms);
    }

    /// <summary>John's resting still is the approved art (variant B), pause mark included.</summary>
    [Fact]
    public Task The_resting_still_matches_the_approved_art() => ScreenshotTests.Session.Dispatch(() =>
    {
        using var art = SkiaSharp.SKBitmap.Decode(Path.Combine(RestArt, "john-resting-b-256-light.png"));
        using var port = RenderRest(CoachId.John);
        var (_, off) = JohnGifTests.Diff(art, port);
        Assert.True(off < 0.001, $"{off:P2} of pixels differ from the art"); // the mark alone is about 0.3%
    }, CancellationToken.None);

    /// <summary>The pause mark stays couch teal and in sight for every coach, hair or not.</summary>
    [Theory]
    [MemberData(nameof(Coaches))]
    public Task The_pause_mark_stays_teal_for_every_coach(CoachId coach) => ScreenshotTests.Session.Dispatch(() =>
    {
        using var port = RenderRest(coach);
        Assert.Equal(new SkiaSharp.SKColor(0x2E, 0x9C, 0xA3), port.GetPixel(159, 57)); // the left bar, at (330, 116) turned 8°
    }, CancellationToken.None);

    static byte[] Pixels(Avalonia.Media.Imaging.Bitmap b)
    {
        using var ms = new MemoryStream();
        b.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return ms.ToArray();
    }

    [Fact]
    public Task The_tray_icon_has_both_hand_pixelled_sizes_for_every_face() => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var pose in (string[])["asleep", "smug", "unimpressed", "watching", "proud", "shocked", "notes", "roast"])
        {
            Assert.NotNull(TrayJohn.Icon(pose));
            var ico = TrayJohn.Ico(pose);
            Assert.Equal(2, BitConverter.ToInt16(ico, 4)); // two images
            Assert.Equal((16, 32), (ico[6], ico[22]));
        }
    }, CancellationToken.None);
    [Fact]
    public Task The_tray_swaps_johns_face_on_state_changes_and_its_tooltip_is_the_hero_note() => ScreenshotTests.Session.Dispatch(async () =>
    {
        var (vm, read, answer) = Vm();
        vm.GameRunning = true;
        var icon = new TrayIcon();
        var tray = new TrayJohn(icon, vm);
        Assert.Equal(vm.HeroPose, tray.Pose);
        Assert.Equal($"Couch Debrief\n{vm.HeroNote}", icon.ToolTipText);
        Assert.Same(TrayJohn.Icon(vm.HeroPose), icon.Icon);

        var saving = vm.OnReplaySaved("a.replay");
        Assert.Equal("notes", tray.Pose); // at once, as the header
        Assert.Same(TrayJohn.Icon("notes"), icon.Icon);
        read.SetResult(DashboardFixture.Game(Now.AddMinutes(-6), false, dc: 4));
        await Until(() => vm.Latest!.TakeState == TakeState.Pending);
        answer.SetResult("Four double commits.");
        await saving;
        Assert.Equal("roast", tray.Pose);
        Assert.Same(TrayJohn.Icon("roast"), icon.Icon);
        Assert.Equal($"Couch Debrief\n{vm.HeroNote}", icon.ToolTipText);
    }, CancellationToken.None);

    [Theory]
    [InlineData(960)]
    [InlineData(720)]
    public Task The_header_john_is_168_by_126_at_any_width(double width) => ScreenshotTests.Session.Dispatch(() =>
    {
        // Beside a conversation; larger while there is nothing in it yet.
        foreach (var (vm, size) in new[] { (AskFixture.Vm(pump: () => Avalonia.Threading.Dispatcher.UIThread.RunJobs()), new Size(168, 126)), (Watching(), new Size(240, 180)) })
        {
            var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
            w.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(size, ScreenshotTests.HeaderJohn(w).Bounds.Size);
            w.Close();
        }
    }, CancellationToken.None);
}
