using System.Reflection;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.AskFixture;

namespace CouchDebrief.Tests;

/// <summary>The window's two views (issue #119): the conversation with the coach, which it opens on, and the dashboard behind a button.</summary>
[Collection(HeadlessUi.Name)]
public sealed class TwoViewsTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("cd-two-views").FullName;
    string Words => Path.Combine(_dir, "debriefs.json");
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    static Task Ui(Action body) => ScreenshotTests.Session.Dispatch(body, CancellationToken.None);
    static Task Still(Action body) => Ui(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    });
    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Settle(Window w) { for (var i = 0; i < 4; i++) { Pump(); w.UpdateLayout(); } }
    static MainWindow Open(MainViewModel vm, double width = 960, double height = 680)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show(); w.Activate(); Settle(w);
        return w;
    }
    static void Press(Window w, PhysicalKey key) { w.KeyPressQwerty(key, RawInputModifiers.None); w.KeyReleaseQwerty(key, RawInputModifiers.None); Settle(w); }
    static void Click(Window w, Point at) { w.MouseMove(at); w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Settle(w); }
    static void Ask(MainViewModel vm, string q) { vm.Question = q; vm.SendQuestionCommand.Execute(null); for (var i = 0; i < 400 && vm.Turn is { Pending: true }; i++) { Pump(); Thread.Sleep(2); } }
    static void Save(MainViewModel vm, string path) { var saving = vm.OnReplaySaved(path); while (!saving.IsCompleted) { Pump(); Thread.Yield(); } Pump(); }

    static ScrollViewer Thread_(Window w) => w.FindControl<TalkView>("TalkPane")!.FindControl<ScrollViewer>("Thread")!;
    static StackPanel Lines(Window w) => w.FindControl<TalkView>("TalkPane")!.FindControl<StackPanel>("Lines")!;
    static double SlideY(Window w) => ((TranslateTransform)Lines(w).RenderTransform!).Y;
    /// <summary>What each thing in the conversation takes on screen, oldest first.</summary>
    static List<(TalkItem Item, double Top, double Bottom)> Places(Window w) =>
        [.. w.FindControl<TalkView>("TalkPane")!.FindControl<ItemsControl>("Items")!.GetRealizedContainers()
            .Select(c => ((TalkItem)c.DataContext!, c.TranslatePoint(default, w)!.Value.Y, c.TranslatePoint(new(0, c.Bounds.Height), w)!.Value.Y)).OrderBy(p => p.Item2)];
    static List<string> Texts(Visual v) => [.. v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text?.Length > 0).Select(t => t.Text!)];
    static List<Border> Chips(Window w, string kind) => [.. w.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains(kind) && b.IsEffectivelyVisible)];
    static Color Brush(string key) => ((ISolidColorBrush)Application.Current!.FindResource(key)!).Color;
    static MainViewModel Shown(bool running = false, IDebriefStore? words = null, Settings? settings = null) => Vm(running, settings, pump: Pump, words: words);

    /// <summary>One game, saved a moment ago while Rocket League runs, with a take on it. A path that is a number is another game, that many minutes later.</summary>
    static MainViewModel One(RocketLeagueMetrics game, IDebriefStore? words = null, GameHistory? history = null, Settings? settings = null)
    {
        var at = Dashboard.PlayedAt(game)!.Value;
        var vm = new MainViewModel(settings ?? WithKey)
        {
            History = history ?? GameHistory.InMemory(), Clock = () => at.AddMinutes(1), GameStartedAt = () => at.AddMinutes(-20), GameRunning = true, Debriefs = words ?? new InMemoryDebriefStore(),
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(path == game.File ? game : Game(at.AddMinutes(int.Parse(path)), true, "2-1")), AskCoach = (_, _, _) => Task.FromResult("Call it before you go."), AskQuestion = (q, _, _, _) => Task.FromResult(Answer(q)),
        };
        vm.Refresh();
        Save(vm, game.File);
        return vm;
    }
    static MatchLabel Label(MainViewModel vm) => vm.Talk.OfType<TalkTake>().Last().Label!;

    // ---- One spot, there and back ----

    [Theory, InlineData(960, false), InlineData(720, false), InlineData(960, true), InlineData(720, true)]
    public Task It_opens_on_the_coach_and_one_spot_goes_there_and_back(double width, bool keyboard) => Still(() =>
    {
        var vm = Shown();
        var w = Open(vm, width);
        var button = w.FindControl<Button>("Switch")!;
        Assert.True(w.FindControl<TalkView>("TalkPane")!.IsEffectivelyVisible);
        Assert.False(w.FindControl<ScrollViewer>("Scroll")!.IsEffectivelyVisible);
        Assert.Contains("Dashboard", Texts(button));
        Assert.Equal("Show the dashboard", AutomationProperties.GetName(button));
        var spot = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), w)!.Value;
        Assert.True(spot.X > width / 2 && spot.Y < 60, $"the button is at {spot}");

        if (keyboard) button.Focus(NavigationMethod.Tab);
        void Go() { if (keyboard) Press(w, PhysicalKey.Space); else Click(w, spot); }
        Go();
        Assert.True(vm.DashboardOpen);
        Assert.False(w.FindControl<TalkView>("TalkPane")!.IsEffectivelyVisible);
        Assert.True(w.FindControl<ScrollViewer>("Scroll")!.IsEffectivelyVisible);
        Assert.Contains("John", Texts(button));
        Assert.Equal("Back to John", AutomationProperties.GetName(button));
        Go();
        Assert.False(vm.DashboardOpen);
        w.Close();
    });

    [Fact]
    public Task His_animation_stops_while_the_dashboard_is_open() => Ui(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        var john = ScreenshotTests.HeaderJohn(w);
        Assert.True(john.Animating);
        vm.DashboardOpen = true;
        Assert.False(john.Animating);
        w.Hide(); w.Show(); w.Activate(); Settle(w); // coming back from the tray does not start it either
        Assert.False(john.Animating);
        vm.DashboardOpen = false;
        Assert.True(john.Animating);
        w.Close();
    });

    // ---- The conversation ----

    [Fact]
    public Task A_new_take_comes_in_at_the_bottom_and_older_ones_stay_above_in_order() => Still(() =>
    {
        var clock = Now;
        var vm = Vm(true, pump: Pump, then: () => clock = clock.AddSeconds(1));
        var w = Open(vm, height: 1400);
        var before = vm.Talk.OfType<TalkTake>().ToList();
        Assert.Equal(["20:05", "20:14", "20:26"], before.Select(t => t.Label!.When));
        Ask(vm, OnMe);
        Save(vm, "now");
        Settle(w);
        var places = Places(w);
        Assert.Same(vm.Talk[^1], places[^1].Item);
        Assert.Equal(vm.Latest, Assert.IsType<TalkTake>(places[^1].Item).Entry);
        Assert.Equal(places.Select(p => p.Item.At), places.Select(p => p.Item.At).Order());
        for (var i = 1; i < places.Count; i++) Assert.True(places[i].Top >= places[i - 1].Bottom);
        Assert.Contains(places, p => p.Item is TalkQuestion);
        w.Close();
    });

    /// <summary>The take of a game that is no longer the newest comes late: its bubble gets it.</summary>
    [Fact]
    public Task A_late_take_of_an_older_game_reaches_its_bubble() => Still(() =>
    {
        var vm = Shown(running: true);
        var older = vm.Replays.Single(r => r.Game == Tonight[0]);
        vm.SetTake(older, TakeState.Pending);
        var bubble = vm.Talk.OfType<TalkTake>().Single(t => t.Entry == older);
        Assert.Equal((false, "John is watching the replay…"), (bubble.Ready, bubble.Note));
        older.Take = "Late, but here.";
        vm.SetTake(older, TakeState.Ready);
        Assert.Same(bubble, vm.Talk.OfType<TalkTake>().Single(t => t.Entry == older));
        Assert.Equal((true, "Late, but here.", ""), (bubble.Ready, bubble.Text, bubble.Note));
    });

    [Theory, InlineData(0, true, "Win 3–2"), InlineData(0, false, "Loss 3–4"), InlineData(1, true, "Win 3–2"), InlineData(1, false, "Loss 3–4")]
    public Task The_label_is_in_your_teams_colour_with_your_goals_first(int team, bool win, string says) => Still(() =>
    {
        var vm = One(Game(Now.AddMinutes(-8), win, win ? "3-2" : "3-4") with { MyTeam = team });
        var w = Open(vm);
        var chip = Assert.Single(Chips(w, "match"));
        var text = Assert.Single(chip.GetVisualDescendants().OfType<TextBlock>());
        Assert.Equal((says, $"{says}, {(team == 0 ? "blue" : "orange")} team"), (text.Text, AutomationProperties.GetName(text)));
        Assert.Equal(Brush(team == 0 ? "TeamBlueBrush" : "TeamOrangeBrush"), ((ISolidColorBrush)chip.Background!).Color); // a win and a loss look the same
        Assert.Equal(Brush("TeamInkBrush"), ((ISolidColorBrush)text.Foreground!).Color);
        w.Close();
    });

    static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Also in Windows' high contrast, where the palette is another one.</summary>
    [Fact]
    public Task Every_label_can_be_read() => Ui(() =>
    {
        var high = (Dictionary<string, Color>)typeof(CouchDebrief.App.Accessibility).GetField("HighContrast", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        foreach (var of in new Func<string, Color>[] { Brush, k => high[k] })
            foreach (var (text, fill) in new[] { ("TeamInkBrush", "TeamBlueBrush"), ("TeamInkBrush", "TeamOrangeBrush"), ("PaperBrush", "PlayerBrush"), ("PaperBrush", "CushionBrush"), ("MutedTextBrush", "CushionBrush") })
                Assert.True(Contrast(of(text), of(fill)) >= 4.5, $"{text} on {fill}: {Contrast(of(text), of(fill)):0.00}");
    });

    [Theory, InlineData(true, 1), InlineData(false, 0), InlineData(null, 0)]
    public Task Overtime_shows_only_when_the_replay_said_so(bool? overtime, int shown) => Still(() =>
    {
        var vm = One(Game(Now.AddMinutes(-8), true, "3-2") with { Overtime = overtime });
        var w = Open(vm);
        Assert.Equal("Win 3–2", Label(vm).Text); // on its own, not part of the result
        Assert.Equal(shown, Texts(w).Count(t => t == "OT"));
        Assert.Equal(shown, w.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "Overtime"));
        w.Close();
    });

    /// <summary>A forfeit can end level. The label says the score and no more; the statistics count it as before.</summary>
    [Fact]
    public Task An_equal_score_is_only_the_score() => Still(() =>
    {
        var vm = One(Game(Now.AddMinutes(-8), false, "3-3"));
        Assert.Equal(("3–3", 0), (Label(vm).Text, Label(vm).Team));
        Assert.Equal("0 W · 1 L", vm.WinLoss);
        var w = Open(vm);
        Assert.DoesNotContain(Texts(w), t => t.Contains("Loss") || t.Contains("Win") || t.Contains("draw", StringComparison.OrdinalIgnoreCase));
        w.Close();
    });

    [Theory, InlineData("W", "Win"), InlineData("L", "Loss")]
    public Task A_take_whose_game_is_no_longer_on_file_keeps_its_result(string result, string says) => Still(() =>
    {
        var words = new InMemoryDebriefStore();
        words.Save(new GameDebrief("gone.replay", Now.AddMinutes(-20), result, "Said long ago."));
        var vm = new MainViewModel(WithKey) { Clock = () => Now, Debriefs = words };
        vm.Refresh();
        Assert.Equal(new MatchLabel(says, null, false, "20:28"), Label(vm));
        var w = Open(vm);
        var chip = Assert.Single(Chips(w, "match"));
        Assert.Equal(Brush("PlayerBrush"), ((ISolidColorBrush)chip.Background!).Color);
        Assert.Equal(says, AutomationProperties.GetName(chip.GetVisualDescendants().OfType<TextBlock>().Single())); // no colour is named
        w.Close();
    });

    // ---- After a restart ----

    static MainViewModel Again(IDebriefStore words, GameHistory history, DateTime now)
    {
        var vm = new MainViewModel(WithKey) { Clock = () => now, Debriefs = words, History = history, HistoryRead = true, AskQuestion = (q, _, _, _) => Task.FromResult(Answer(q)) };
        vm.Refresh();
        vm.Restore();
        return vm;
    }

    [Fact]
    public Task Takes_summaries_and_questions_are_back_after_a_restart() => Still(() =>
    {
        var vm = Shown(words: FileDebriefStore.Load("me", Words));
        Ask(vm, GoalsAgainst);
        static List<string> Said(MainViewModel v) => [.. v.Talk.Where(t => t is not (TalkNow or TalkDay)).Select(t => $"{t.GetType().Name}|{t.Text}|{(t as TalkTake)?.Label}|{(t as TalkSummary)?.Record.Split(" in ")[0]}")];
        var before = Said(vm);
        Assert.Equal(["TalkTake", "TalkTake", "TalkTake", "TalkSummary", "TalkQuestion", "TalkAnswer"], before.Select(s => s.Split('|')[0]));

        var next = Again(FileDebriefStore.Load("me", Words), vm.History, Now.AddDays(1));
        Assert.Equal(before.Order(), Said(next).Order()); // the label's time is the match's, so it is the same
        Assert.Equal("Yesterday", next.Talk[0].Text);
        Assert.IsType<TalkNow>(next.Talk[^1]);
    });

    /// <summary>The AI is told what was asked in this run, not what is only on screen from an earlier one.</summary>
    [Fact]
    public Task The_ai_gets_only_this_sessions_questions() => Still(() =>
    {
        var words = new InMemoryDebriefStore();
        words.Save(new QuestionDebrief(Now.AddDays(-1), "An old one?", "An old answer."));
        var asked = new List<int>();
        var vm = Shown(words: words);
        vm.AskQuestion = (_, earlier, _, _) => { asked.Add(earlier.Count); return Task.FromResult("ok"); };
        Ask(vm, "one");
        Ask(vm, "two");
        Assert.Equal([0, 1], asked);
        Assert.Equal(["one", "two"], vm.Talk.OfType<TalkQuestion>().Select(t => t.Text));
        vm.OpenPiles(); // the old one is in its own session
        Assert.Equal(["An old one?", "one", "two"], vm.Talk.OfType<TalkQuestion>().Select(t => t.Text));
    });

    [Fact]
    public Task Another_players_questions_do_not_show() => Still(() =>
    {
        var words = FileDebriefStore.Load("me", Words);
        words.SetPlayer("me");
        var vm = Shown(words: words);
        Ask(vm, GoalsAgainst);
        words.SetPlayer("other");
        _ = vm.OnPlayerChanged();
        vm.Refresh();
        Assert.DoesNotContain(vm.Talk, t => t is TalkQuestion or TalkAnswer);
        Assert.Empty(FileDebriefStore.Load("other", Words).Questions());
        Assert.Empty(FileDebriefStore.Load("third", Words).Questions());
    });

    /// <summary>Files as version 0.4 wrote them, with none of what is new.</summary>
    [Fact]
    public void Files_from_before_load_as_they_are()
    {
        File.WriteAllText(Words, """
            {"Version":1,"PlayerId":"me","Games":{"a.replay":{"File":"a.replay","PlayedAt":"2026-12-16T20:30:00","Result":"W","Take":"Clean win."}},
             "Sessions":[{"Start":"2026-12-16T20:00:00","End":"2026-12-16T20:41:00","Files":["a.replay"],"Wins":1,"Losses":0,"Summary":"One win."}]}
            """);
        var words = FileDebriefStore.Load("me", Words);
        Assert.Equal(("Clean win.", "One win.", 0), (words.Games().Single().Take, words.Sessions().Single().Summary, words.Questions().Count));
        Assert.False(File.Exists(Words + ".bad"));
        words.Save(new QuestionDebrief(Now, "q", "a"));
        var next = FileDebriefStore.Load("me", Words);
        Assert.Equal(("Clean win.", "One win.", "a"), (next.Games().Single().Take, next.Sessions().Single().Summary, next.Questions().Single().Answer));

        var history = Path.Combine(_dir, "history.json");
        var h = GameHistory.Load("me", history);
        h.SetPlayer("me");
        h.Add(Tonight[0], Now.ToUniversalTime());
        h.Save();
        File.WriteAllText(history, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(history), "\"Overtime\":(true|false),?", ""));
        Assert.DoesNotContain("Overtime", File.ReadAllText(history));
        var old = Assert.Single(GameHistory.Load("me", history).AllGames());
        Assert.Equal((Tonight[0].Score, null), (old.Score, old.Overtime));

        var settings = Path.Combine(_dir, "settings.json");
        File.WriteAllText(settings, """{"PlayerId":"me","PlayerName":"Kestrel","CoachFirstName":"Agnes","CoachVariant":1,"AiModel":"x"}""");
        Assert.Equal(("me", "Agnes", "x"), (Settings.Load(settings).PlayerId, Settings.Load(settings).CoachFirst, Settings.Load(settings).AiModel));
    }

    [Fact]
    public void Only_the_newest_200_questions_are_kept()
    {
        var words = FileDebriefStore.Load("me", Words);
        for (var i = 0; i < 203; i++) words.Save(new QuestionDebrief(Now.AddMinutes(i), $"q{i}", "a"));
        Assert.Equal((200, "q3", "q202"), (FileDebriefStore.Load("me", Words).Questions().Count, words.Questions()[0].Question, words.Questions()[^1].Question));
    }

    // ---- While Rocket League runs, and what moves ----

    static bool Moves(Window w) => w.GetVisualDescendants().OfType<Control>().Any(c => c.IsAnimating(Visual.OpacityProperty) || c.IsAnimating(Visual.RenderTransformProperty)) || SlideY(w) != 0;

    /// <summary>With motion on, as in the app. His new line is at the bottom and fully there in the first frame, also in a window that was out of sight.</summary>
    [Theory, InlineData("open"), InlineData("hidden"), InlineData("minimized")]
    public Task A_game_that_starts_brings_a_new_bubble_at_once(string window) => Ui(() =>
    {
        var clock = Now;
        var vm = Vm(pump: Pump, then: () => clock = clock.AddSeconds(1));
        var w = Open(vm);
        Assert.IsType<TalkSummary>(vm.Talk[^1]);
        if (window == "hidden") w.Hide(); else if (window == "minimized") w.WindowState = WindowState.Minimized;
        vm.GameRunning = true;
        if (window == "hidden") w.Show(); else w.WindowState = WindowState.Normal;
        Settle(w); // the layout before the first frame, no time passes
        var (item, top, bottom) = Places(w)[^1];
        Assert.IsType<TalkNow>(item);
        Assert.Equal(vm.Coach, item.Text);
        var view = Thread_(w);
        var from = view.TranslatePoint(default, w)!.Value.Y;
        Assert.True(top >= from && bottom <= from + view.Bounds.Height + 1, $"the bubble is at {top} to {bottom}, the view at {from} to {from + view.Bounds.Height}");
        var words = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == vm.Coach);
        Assert.All(words.GetSelfAndVisualAncestors(), v => Assert.Equal(1, v.Opacity));
        Assert.False(Moves(w));
        w.Close();
    });

    [Theory, InlineData("open"), InlineData("hidden"), InlineData("minimized")]
    public Task A_new_bubble_does_not_move_the_others_while_the_game_runs(string window) => Ui(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        if (window == "hidden") w.Hide(); else if (window == "minimized") w.WindowState = WindowState.Minimized;
        Ask(vm, OnMe);
        Pump();
        Assert.False(Moves(w));
        Assert.Null(((TranslateTransform)Lines(w).RenderTransform!).Transitions);
        w.Close();
    });

    /// <summary>The push with the game closed, and what ends it early: a game, the tray, the dashboard. Every bubble is where it belongs then.</summary>
    [Theory, InlineData("game"), InlineData("hidden"), InlineData("minimized"), InlineData("dashboard"), InlineData("nothing")]
    public Task The_push_ends_at_its_place_whatever_comes(string what) => Ui(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        vm.AskQuestion = (_, _, _, _) => new TaskCompletionSource<string>().Task;
        vm.Question = Week;
        vm.SendQuestionCommand.Execute(null);
        Settle(w);
        Assert.True(SlideY(w) > 1, $"nothing moves: {SlideY(w)}"); // the thread starts lower and slides up
        Assert.All(Lines(w).GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("words")), t => Assert.Equal(1, t.Opacity)); // no fade
        switch (what)
        {
            case "game": vm.GameRunning = true; Assert.Equal(0, SlideY(w)); break; // in the same moment
            case "hidden": w.Hide(); break;
            case "minimized": w.WindowState = WindowState.Minimized; break;
            case "dashboard": vm.DashboardOpen = true; break;
        }
        if (what != "nothing") Assert.Equal(0, SlideY(w));
        w.Show(); w.WindowState = WindowState.Normal; vm.DashboardOpen = false;
        for (var since = System.Diagnostics.Stopwatch.StartNew(); since.ElapsedMilliseconds < 400; Thread.Sleep(5)) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Settle(w); }
        Assert.Equal(0, SlideY(w));
        w.Close();
    });

    [Fact]
    public Task Switching_the_view_moves_nothing() => Ui(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        foreach (var open in new[] { true, false })
        {
            vm.DashboardOpen = open;
            Settle(w);
            Assert.False(Moves(w));
            Assert.All(new Control[] { w.FindControl<TalkView>("TalkPane")!, w.FindControl<ScrollViewer>("Scroll")! }, c => Assert.Equal((1d, true), (c.Opacity, c.Transitions is null or { Count: 0 })));
        }
        w.Close();
    });

    /// <summary>A conversation of more than one screen, read further up: new bubbles, also when the oldest one leaves, hold the place and the focus.</summary>
    [Theory, InlineData(15), InlineData(60)]
    public Task A_new_bubble_leaves_the_reading_place_and_the_focus_alone(int questions) => Still(() =>
    {
        var words = new InMemoryDebriefStore();
        for (var i = 0; i < questions; i++) words.Save(new QuestionDebrief(Now.AddDays(-1).AddMinutes(i), $"Question {i}?", string.Join(" ", Enumerable.Repeat($"Answer {i}.", 1 + i % 5 * 9))));
        var vm = One(Game(Now.AddMinutes(-8), true, "3-1"), words);
        vm.OpenPiles();
        var w = Open(vm);
        Assert.Equal(Math.Min(40, 2 * questions + 1), vm.Talk.Count(t => t is not (TalkDay or TalkNow or TalkSession)));
        var view = Thread_(w);
        Assert.True(view.Offset.Y >= view.Extent.Height - view.Viewport.Height - 2); // it opens at the newest
        view.Offset = view.Offset.WithY(view.Extent.Height / 2);
        var settings = w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Settings");
        settings.Focus(NavigationMethod.Tab);
        Settle(w);
        var from = view.TranslatePoint(default, w)!.Value.Y;
        var (reading, top, _) = Places(w).First(p => p.Bottom > from);
        for (var i = 0; i < 2; i++)
        {
            Save(vm, $"{i + 1}");
            Settle(w);
            Assert.Equal(i + 2, vm.Talk.OfType<TalkTake>().Count());
            Assert.Equal(top, Places(w).Single(p => p.Item == reading).Top, 1.0);
            Assert.Same(settings, w.FocusManager!.GetFocusedElement());
        }
        w.Close();
    });

    // ---- Where the focus goes when what had it goes away ----

    static Button Link(Window w, string text) => w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.Content as string == text);
    static bool Ringed(Control c) => c.Classes.Contains(":focus-visible");

    /// <summary>The goal line opens the dashboard on the goal, and the focus goes with it.</summary>
    [Theory, InlineData(8, "End goal", true), InlineData(8, "End goal", false), InlineData(15, "Next goal", true), InlineData(15, "Next goal", false)]
    public Task The_goal_line_passes_the_focus_to_the_goal(int played, string first, bool keyboard) => Still(() =>
    {
        var vm = GoalFixture.Running(played: played);
        for (var i = 0; i < 400 && played == 15 && vm.GoalPending; i++) { Pump(); Thread.Sleep(2); }
        var w = Open(vm);
        var line = w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("goalline"));
        if (keyboard) { line.Focus(NavigationMethod.Tab); Press(w, PhysicalKey.Enter); }
        else Click(w, line.TranslatePoint(new(line.Bounds.Width / 2, line.Bounds.Height / 2), w)!.Value);
        Assert.True(vm.DashboardOpen);
        var on = Assert.IsType<Button>(w.FocusManager!.GetFocusedElement());
        Assert.Equal((first, keyboard), (on.Content as string, Ringed(on)));
        w.Close();
    });

    /// <summary>Enter held a moment too long on the goal line must not end the goal it leads to.</summary>
    [Theory, InlineData(8), InlineData(15)]
    public Task A_held_key_presses_only_what_it_was_pressed_on(int played) => Still(() =>
    {
        var vm = GoalFixture.Running(played: played);
        for (var i = 0; i < 400 && played == 15 && vm.GoalPending; i++) { Pump(); Thread.Sleep(2); }
        var w = Open(vm);
        w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("goalline")).Focus(NavigationMethod.Tab);
        for (var i = 0; i < 4; i++) { w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Settle(w); }
        Assert.Equal((true, played == 8, played == 15, false), (vm.DashboardOpen, vm.GoalRunning, vm.GoalDone, vm.GoalEnding));
        w.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        if (played == 8) { Press(w, PhysicalKey.Enter); Assert.True(vm.GoalEnding); } // a new press counts
        w.Close();
    });

    /// <summary>The game closes and the summary comes in: the links go from under the take, and the focus goes to the ones beside it.</summary>
    [Theory, InlineData("Copy", "Copy"), InlineData("Save as image", "Save as image"), InlineData("See the 4 goals against", "Copy")]
    public Task The_focus_follows_the_links_of_a_take_that_is_no_longer_the_newest(string from, string to) => Still(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        var link = Link(w, from);
        var take = (TalkItem)link.DataContext!;
        link.Focus(NavigationMethod.Tab);
        Settle(w);
        vm.GameRunning = false;
        Settle(w);
        Assert.IsType<TalkSummary>(vm.Newest());
        Assert.False(link.IsEffectivelyVisible);
        var on = Assert.IsType<Button>(w.FocusManager!.GetFocusedElement());
        Assert.Equal((to, take, true, true), (on.Content as string, (TalkItem)on.DataContext!, on.IsEffectivelyVisible, Ringed(on)));
        w.Close();
    });

    /// <summary>A take that never came has no links beside it: what its error offers is next, and the question field when that is nothing.</summary>
    [Theory, InlineData(TakeState.Failed, "Try again"), InlineData(TakeState.NoKey, "Set up the coach"), InlineData(TakeState.UsedUp, null)]
    public Task Without_a_link_beside_it_the_focus_goes_to_the_error_or_the_question_field(TakeState error, string? offer) => Still(() =>
    {
        var goals = Tonight[^1];
        var vm = new MainViewModel(error switch { TakeState.Failed => WithKey, TakeState.NoKey => new Settings { SaveReminderAsked = true }, _ => new Settings { UseCopilot = true, CopilotTokenProtected = "x", SaveReminderAsked = true } })
        {
            History = GameHistory.InMemory(), Clock = () => Now, GameStartedAt = () => Now.AddHours(-1), GameRunning = true, Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(goals),
            AskCoach = (_, _, _) => throw new CoachTakeException(error), AskSession = (_, _, _) => Task.FromResult("A loss."),
        };
        vm.Refresh();
        Save(vm, "a");
        var w = Open(vm);
        Link(w, "See the 4 goals against").Focus(NavigationMethod.Tab);
        Settle(w);
        vm.GameRunning = false;
        Settle(w);
        var on = w.FocusManager!.GetFocusedElement() as Control;
        Assert.True(on is { IsEffectivelyVisible: true });
        if (offer is null) Assert.Equal("Box", on.Name); else Assert.Equal(offer, Assert.IsType<Button>(on).Content);
        w.Close();
    });

    /// <summary>Behind Rocket League, or the app's own Settings, the window takes nothing: the focus is passed on when the player comes back to it.</summary>
    [Fact]
    public Task A_window_that_is_not_in_front_stays_there_and_passes_the_focus_on_later() => Still(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        Link(w, "Copy").Focus(NavigationMethod.Tab);
        Settle(w);
        var field = new TextBox();
        var other = new Window { Content = field, Width = 300, Height = 200 };
        other.Show(); other.Activate(); field.Focus();
        Deactivate(w); // the headless platform lets two windows be in front at once
        Settle(other); Settle(w);
        var activated = 0;
        w.Activated += (_, _) => activated++;
        vm.GameRunning = false;
        Settle(w); Settle(other);
        Assert.Equal((false, true, 0, true), (w.IsActive, other.IsActive, activated, field.IsFocused));
        other.KeyTextInput("gg"); Settle(other);
        Assert.Equal("gg", field.Text);

        w.Activate(); Settle(w);
        var on = Assert.IsType<Button>(w.FocusManager!.GetFocusedElement());
        Assert.Equal(("Copy", true), (on.Content as string, on.IsEffectivelyVisible));
        other.Close(); w.Close();
    });

    static void Deactivate(Window w)
    {
        var platform = typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(w)!;
        ((Action?)platform.GetType().GetProperty("Deactivated")!.GetValue(platform))!.Invoke();
    }

    /// <summary>The same with only the game in front, where the link keeps the focus until it goes.</summary>
    [Fact]
    public Task Behind_the_game_the_focus_waits_too() => Still(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        Link(w, "Copy").Focus(NavigationMethod.Tab);
        Settle(w);
        Deactivate(w);
        var activated = 0;
        w.Activated += (_, _) => activated++;
        vm.GameRunning = false;
        Settle(w);
        Assert.Equal((false, 0), (w.IsActive, activated));
        Assert.False(w.FocusManager!.GetFocusedElement() is Button { IsEffectivelyVisible: true });

        w.Activate(); Settle(w);
        Assert.Equal((1, "Copy", true), (activated, (w.FocusManager.GetFocusedElement() as Button)?.Content as string, w.IsActive));
        w.Close();
    });

    /// <summary>The focus somewhere else is left there.</summary>
    [Fact]
    public Task A_focus_that_moved_on_is_not_called_back() => Still(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        Link(w, "Copy").Focus(NavigationMethod.Tab);
        Settle(w);
        var box = w.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "Box");
        box.Focus();
        vm.GameRunning = false;
        Settle(w);
        Assert.Same(box, w.FocusManager!.GetFocusedElement());
        w.Close();
    });

    /// <summary>A take comes on its way while a question is being typed: the field keeps the focus, the words and the caret, and the window stays where it is.</summary>
    [Theory, InlineData(true, true, false), InlineData(true, false, false), InlineData(false, true, false), InlineData(false, false, false), InlineData(true, false, true), InlineData(false, true, true)]
    public Task A_take_that_comes_leaves_the_question_being_typed_alone(bool running, bool inFront, bool fails) => Still(() =>
    {
        var at = Now.AddMinutes(-8);
        List<TaskCompletionSource<string>> asked = [];
        var vm = new MainViewModel(WithKey)
        {
            Clock = () => Now, GameStartedAt = () => at.AddMinutes(-20), GameRunning = running, Wait = (_, _) => Task.CompletedTask,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(Game(at.AddMinutes(int.Parse(path)), true, "2-1")), AskCoach = (_, _, _) => { asked.Add(new()); return asked[^1].Task; },
        };
        vm.Refresh();
        void Until(Func<bool> done) { for (var i = 0; i < 500 && !done(); i++) { Pump(); Thread.Sleep(1); } Assert.True(done()); }
        _ = vm.OnReplaySaved("0"); Until(() => asked.Count == 1); asked[0].SetResult("The first."); Pump();
        var w = Open(vm);
        var box = w.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "Box");
        box.Focus(); w.KeyTextInput("Where was"); box.CaretIndex = 3; Settle(w);
        if (!inFront) { Deactivate(w); Settle(w); }
        var activated = 0;
        w.Activated += (_, _) => activated++;
        void Alone() => Assert.Equal((box, "Where was", 3, inFront, 0), (w.FocusManager!.GetFocusedElement(), box.Text, box.CaretIndex, w.IsActive, activated));
        Alone();

        _ = vm.OnReplaySaved("1"); Settle(w); Alone(); // being read
        Until(() => asked.Count == 2); Settle(w); Alone(); // being asked
        if (fails) asked[1].SetException(new CoachTakeException(TakeState.Failed)); else asked[1].SetResult("The second.");
        Settle(w); Alone();
        Assert.Equal((!fails, fails ? "Try again" : ""), (vm.Newest().Ready, vm.Newest().Action));
        w.Close();
    });

    // ---- What is on both views, and the ways between them ----

    [Fact]
    public Task The_save_band_is_the_same_over_both_views() => Still(() =>
    {
        foreach (var width in new[] { 960, 720 })
        {
            var vm = Shown(running: true, settings: WithKey with { SaveReminder = true });
            var w = Open(vm, width);
            vm.Reminder = ReminderShows.SaveIt;
            Settle(w);
            var band = w.FindControl<SaveBand>("Band")!;
            var talk = (band.IsEffectivelyVisible, band.TranslatePoint(default, w), band.Bounds.Size, Assert.Single(Texts(band)));
            vm.DashboardOpen = true;
            Settle(w);
            Assert.True(band.IsEffectivelyVisible);
            Assert.Equal(talk, (band.IsEffectivelyVisible, band.TranslatePoint(default, w), band.Bounds.Size, Assert.Single(Texts(band))));
            ScreenshotTests.Keep(w, $"views-band-over-dashboard-{width}x680");
            w.Close();
        }
    });

    [Fact]
    public Task The_goals_against_open_the_dashboard_at_that_game() => Still(() =>
    {
        var vm = Shown(running: true);
        var w = Open(vm);
        var link = w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "See the 4 goals against");
        Click(w, link.TranslatePoint(new(link.Bounds.Width / 2, link.Bounds.Height / 2), w)!.Value);
        Assert.True(vm.DashboardOpen);
        var card = w.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("cushion") && b.IsEffectivelyVisible && b.DataContext == vm.Latest);
        var top = card.TranslatePoint(default, w)!.Value.Y;
        Assert.True(top >= 0 && top < w.Height, $"the card is at {top}");
        Assert.Equal(4, card.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("showme") && b.IsEffectivelyVisible));
        w.Close();
    });

    [Fact]
    public Task He_says_something_while_the_dashboard_is_open_and_the_way_back_has_a_mark() => Still(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        Assert.False(vm.HasNews);
        vm.DashboardOpen = true;
        vm.Refresh();
        Assert.Equal((false, "Back to John"), (vm.HasNews, vm.SwitchName));
        Ask(vm, OnMe);
        Settle(w);
        Assert.True(vm.DashboardOpen); // the view is yours to change
        var button = w.FindControl<Button>("Switch")!;
        Assert.Equal("Back to John, something new", AutomationProperties.GetName(button));
        Assert.True(button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single().IsEffectivelyVisible);
        vm.DashboardOpen = false;
        vm.DashboardOpen = true;
        Assert.Equal((false, "Back to John"), (vm.HasNews, vm.SwitchName)); // seen
        w.Close();
    });

    [Fact]
    public Task A_goal_has_one_line_here_that_opens_the_dashboard() => Still(() =>
    {
        var vm = GoalFixture.Running(played: 8);
        var w = Open(vm);
        var line = w.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("goalline"));
        Assert.True(line.IsEffectivelyVisible);
        Assert.Equal($"{vm.GoalTitle} · 8 of 15", AutomationProperties.GetName(line));
        Click(w, line.TranslatePoint(new(line.Bounds.Width / 2, line.Bounds.Height / 2), w)!.Value);
        Assert.True(vm.DashboardOpen);
        Assert.False(line.IsEffectivelyVisible);
        w.Close();
    });

    // ---- Words ----

    /// <summary>What was below him is on the other view now, so no line may point down.</summary>
    [Fact]
    public Task No_line_of_his_points_below() => Still(() =>
    {
        var lines = new List<string>();
        foreach (var story in Enum.GetValues<GoalFixture.Story>())
            foreach (var played in new[] { 0, 8, 15 })
            {
                var g = GoalFixture.Running(played: played, story: story);
                Pump();
                lines.AddRange([g.Coach, g.Newest().Text, g.GoalLine]);
            }
        foreach (var vm in new[] { Shown(), Shown(true), Vm(games: false), Vm(saved: false), Vm(true, saved: false) }) lines.AddRange([vm.Coach, vm.Newest().Text, vm.HeroNote]);
        foreach (var minutes in new[] { 0, 30, 90, 200 })
            foreach (var running in new[] { true, false })
                lines.Add(DashboardTests.Line(DashboardFixture.HistoryWithPast(Now).Games(), [new(Now.AddMinutes(-minutes), Now)], running, Now));
        Assert.Contains(lines, l => l.Contains("dashboard"));
        Assert.DoesNotContain(lines, l => l.Contains("below", StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public Task The_coachs_own_name_and_pronouns_are_in_both_views() => Still(() =>
    {
        var agnes = WithKey with { Coach = CoachId.Vanessa, CoachFirstName = "Agnes" };
        foreach (var make in new Func<MainViewModel>[] { () => Shown(settings: agnes), () => Shown(true, settings: agnes), () => Vm(games: false, settings: agnes), () => Vm(games: false, settings: new() { Coach = CoachId.Vanessa, CoachFirstName = "Agnes" }) })
        {
            var vm = make();
            var w = Open(vm, height: 1400);
            foreach (var open in new[] { false, true })
            {
                vm.DashboardOpen = open;
                vm.AskQuestion = (_, _, _, _) => new TaskCompletionSource<string>().Task;
                if (!open && vm.CanAsk) { vm.Question = "q"; vm.SendQuestionCommand.Execute(null); }
                Settle(w);
                var all = Texts(w).Concat(w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).SelectMany(c => new[] { AutomationProperties.GetName(c), AutomationProperties.GetHelpText(c), (c as TextBox)?.PlaceholderText })).OfType<string>().ToList();
                Assert.All(all, t => Assert.DoesNotMatch(@"(?i)\b(john|he|his|him|he'll|he's)\b", t));
                Assert.Contains(all, t => t.Contains("Agnes"));
            }
            w.Close();
        }
    });

    /// <summary>A download counts in its bubble, line and bar, and a screen reader is not told every percent.</summary>
    [Fact]
    public Task A_download_counts_in_the_conversation() => Still(() =>
    {
        var runtime = new CopilotRuntime { Stage = RuntimeStage.Missing, IsOnDisk = () => false, Fetch = (_, _) => new TaskCompletionSource().Task };
        var vm = Vm(settings: new Settings { UseCopilot = true, CopilotTokenProtected = "x", SaveReminderAsked = true }, saved: false, runtime: runtime, pump: Pump);
        _ = vm.Runtime.Start();
        vm.Runtime.Stage = RuntimeStage.Downloading;
        var w = Open(vm);
        foreach (var percent in new[] { 12, 42 })
        {
            vm.Runtime.Percent = percent;
            Settle(w);
            var bar = w.GetVisualDescendants().OfType<ProgressBar>().Single(b => b.IsEffectivelyVisible);
            Assert.Equal((false, percent, "Download"), (bar.IsIndeterminate, (int)bar.Value, AutomationProperties.GetName(bar)));
            var note = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Classes.Contains("note"));
            Assert.Contains($"{percent}%", note.Text);
            Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(note));
        }
        w.Close();
    });

    /// <summary>The offer to update waits while he is thinking about a question: the pending answer is the newest thing.</summary>
    [Fact]
    public Task An_update_does_not_come_under_a_pending_answer() => Still(() =>
    {
        var vm = Shown();
        var wait = new TaskCompletionSource<string>();
        vm.AskQuestion = (_, _, _, _) => wait.Task;
        vm.Question = OnMe;
        vm.SendQuestionCommand.Execute(null);
        vm.Update = UpdateStage.Available;
        vm.Refresh();
        Assert.IsType<TalkAnswer>(vm.Talk[^1]);
    });

    // ---- Every stage at both sizes ----

    static readonly (string Name, Func<MainViewModel> Make)[] Stages =
    [
        ("01-first-run", () => Vm(games: false, settings: new Settings())),
        ("02-nothing-said-yet", () => Vm(saved: false)),
        ("03-take", () => Shown(true)),
        ("04-summary", () => Shown()),
        ("05-question", () => { var vm = Shown(); Ask(vm, GoalsAgainst); return vm; }),
        ("06-long-question", () => { var vm = Shown(); Ask(vm, Polish); return vm; }),
        ("07-orange-overtime", () => One(Game(Now.AddMinutes(-8), true, "3-2") with { MyTeam = 1, Overtime = true, TeamSize = 3 })),
        ("08-game-starts", () => { var clock = Now; var vm = Vm(pump: Pump, then: () => clock = clock.AddSeconds(1)); vm.GameRunning = true; return vm; }),
        ("09-goal", () => GoalFixture.Running(played: 8)),
        ("10-long-name", () => Shown(settings: WithKey with { CoachFirstName = "Maximiliana Aleksandra" })),
        ("11-reminder-offer", () => { var vm = Shown(settings: WithKey with { SaveReminder = true }); vm.StatsApi = StatsApiStage.NeedsRestart; return vm; }),
    ];

    /// <summary>Both views at the usual and the narrowest width: nothing is cut off or leaves the window, and the question field is in sight.</summary>
    [Fact]
    public Task Both_views_work_at_both_sizes() => Still(() =>
    {
        foreach (var (name, make) in Stages)
            foreach (var width in new[] { 960, 720 })
                foreach (var dashboard in new[] { false, true })
                {
                    var vm = make();
                    vm.DashboardOpen = dashboard;
                    var w = ScreenshotTests.Open(() => new MainWindow { DataContext = vm }, width, 680, false, $"{name} {width} dashboard {dashboard}");
                    Settle(w);
                    if (!dashboard)
                    {
                        var ask = w.FindControl<TalkView>("TalkPane")!.FindControl<AskHero>("Ask")!;
                        if (ask.IsEffectivelyVisible) Assert.True(ask.TranslatePoint(new(0, ask.Bounds.Height), w)!.Value.Y <= 680, $"{name} {width}: the field is under the edge");
                        Assert.All(Places(w), p => Assert.True(p.Bottom <= 681, $"{name} {width}: {p.Item.Text}"));
                    }
                    ScreenshotTests.Keep(w, $"views-{name}-{(dashboard ? "dashboard" : "talk")}-{width}x680");
                    w.Close();
                }
    });
}
