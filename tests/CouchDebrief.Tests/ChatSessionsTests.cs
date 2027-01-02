using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Earlier sessions in the conversation: they fold into piles when a new one starts, and a replay saved late goes to its own place and says so.</summary>
[Collection(HeadlessUi.Name)]
public class ChatSessionsTests
{
    static DateTime On(int day, int hour, int minute) => new(2026, 12, day, hour, minute, 0);

    static readonly (DateTime At, string Score, string Take)[] Before =
    [
        (On(14, 19, 12), "2-4", "Six double commits. You and your mate keep proposing to the same ball. One of you has to say no."),
        (On(14, 19, 21), "3-2", "Three saves in the last minute. Keep sitting that deep when you're one up."),
        (On(14, 19, 33), "1-2", "13% of the game on zero boost. Grab the small pads on your way back."),
        (On(15, 20, 18), "4-6", "Four shots, four misses. Take the touch to set it up before you swing."),
        (On(15, 20, 39), "2-3", "Five double commits, three after going behind. Down a goal, the second man waits."),
        (On(15, 20, 53), "4-1", "One double commit all game. That's what calling it early looks like."),
        (On(16, 21, 3), "4-3", "You scored and still got back for two saves. More of that."),
        (On(16, 21, 11), "4-3", "Every shot on target. Keep taking that extra touch."),
        (On(16, 21, 22), "1-3", "You were last back on all three goals. If your mate is up, you stay home."),
        (On(16, 21, 34), "5-1", "Zero whiffs. Your car and the ball are finally on speaking terms."),
    ];
    static readonly (DateTime At, string Score, string Take)[] Tonight =
    [
        (On(17, 20, 7), "1-3", "Five double commits, three of them after you went behind. Down a goal, the second man waits. That's you."),
        (On(17, 20, 24), "3-1", "One double commit and four shots on target. Keep shouting \"mine\"."),
        (On(17, 20, 33), "2-3", "Five missed shots when a normal loss of yours has two. Set it up before you shoot."),
        (On(17, 20, 41), "4-2", "Two saves on the line. Your mate owes you a drink."),
        (On(17, 20, 52), "3-0", "Clean sheet, and you were never caught upfield. Play the next one the same way."),
    ];
    static readonly (DateTime At, string Score, string Take) LateTonight = (On(17, 20, 16), "2-3", "Three missed shots, all from your own half. Carry it over midfield first.");
    static readonly (DateTime At, string Score, string Take) LateTuesday = (On(15, 20, 29), "5-4", "Overtime, and you were the one who stayed back. That's the whole game right there.");

    static RocketLeagueMetrics Metrics((DateTime At, string Score, string Take) g)
    {
        var win = g.Score[0] > g.Score[2];
        return DashboardFixture.Game(g.At, win, dc: win ? 2 : 5) with { Score = g.Score, MyTeam = g.At.Minute % 2 };
    }

    sealed class Evening
    {
        public DateTime Now = On(17, 19, 50);
        public readonly MainViewModel Vm;
        readonly Dictionary<string, (RocketLeagueMetrics Game, string Take)> _files = [];
        /// <summary>Takes the place of the words in the list: a take that comes in piece by piece.</summary>
        public Func<Action<string>, Task<string>>? Writes;

        public Evening(bool older = true)
        {
            var history = GameHistory.InMemory();
            var words = new InMemoryDebriefStore();
            List<PlaySession> log = [];
            if (older)
            {
                foreach (var g in Before)
                {
                    var m = Metrics(g);
                    history.Add(m, g.At.ToUniversalTime());
                    words.Save(new GameDebrief(m.File, g.At, m.Result, g.Take));
                }
                foreach (var day in Before.GroupBy(g => g.At.Date))
                {
                    var (start, end) = (day.First().At.AddMinutes(-9), day.Last().At.AddMinutes(3));
                    log.Add(new(start, end));
                    var games = day.Select(Metrics).ToList();
                    words.Save(new SessionDebrief(start, end, [.. games.Select(g => g.File)], games.Count(g => g.Result == "W"), games.Count(g => g.Result == "L"),
                        day.Key.Day == 16 ? "Three wins, and you hit the target in every one of them. The loss was the one where nobody stayed home." : null));
                }
            }
            Vm = new MainViewModel(new Settings { AiModel = "x", AiKeyProtected = "x", StartupAsked = true, SaveReminderAsked = true })
            {
                History = history, Debriefs = words, PlaySessions = log, Clock = () => Now,
                Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(_files[path].Game),
                AskCoach = (game, soFar, _) => Writes?.Invoke(soFar) ?? Task.FromResult(_files.Values.First(f => f.Game.File == game.File).Take),
            };
            Vm.Restore();
            Vm.Refresh();
            Pump();
        }

        public void Start() { Now = On(17, 19, 58); Vm.GameRunning = true; Pump(); }
        /// <summary>The app opened again on the same files, the game closed.</summary>
        public MainViewModel Again()
        {
            var vm = new MainViewModel(Vm.Settings) { History = Vm.History, Debriefs = Vm.Debriefs, PlaySessions = Vm.PlaySessions, Clock = () => Now };
            vm.Restore();
            vm.Refresh();
            Pump();
            return vm;
        }
        public void Save((DateTime At, string Score, string Take) g, DateTime? at = null)
        {
            Now = at ?? g.At;
            var file = $"{g.At:ddHHmm}";
            _files[file] = (Metrics(g), g.Take);
            _ = Vm.OnReplaySaved(file);
            Pump();
        }
        public void PlayTonight(int games = 5) { Start(); foreach (var g in Tonight.Take(games)) Save(g); }
    }

    static void Pump() { for (var i = 0; i < 20; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(2); } }

    static readonly (string Name, double Width, double Height)[] Sizes = [("960", 960, 680), ("720", 720, 680), ("full", 960, 1700)];

    static void Shots(MainViewModel vm, string stage, bool scrolled = false)
    {
        foreach (var (size, width, height) in Sizes)
        {
            var w = Open(vm, width, height);
            if (scrolled && height < 1000 && vm.Talk.LastOrDefault(t => t is TalkOlder or TalkSession) is { } fold)
            {
                var thread = Thread_(w); // as the player sees it after scrolling up to the fold
                thread.Offset = thread.Offset.WithY(thread.Offset.Y + Bubble(w, fold).TranslatePoint(default, thread)!.Value.Y - (stage.Contains("folded") ? 70 : 330));
                Pump();
            }
            Keep(w, stage, size);
            w.Close();
        }
    }

    static MainWindow Open(MainViewModel vm, double width, double height)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        w.Activate();
        Pump();
        return w;
    }

    static void Keep(Window w, string stage, string size)
    {
        Pump();
        foreach (var t in w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
            Assert.True(t.TranslatePoint(new Point(t.Bounds.Width, 0), w)!.Value.X <= w.Width + 0.5, $"{stage} {size}: \"{t.Text}\" is cut off");
        ScreenshotTests.Keep(w, $"chat-{stage}-{size}");
    }

    static ScrollViewer Thread_(Window w) => w.GetVisualDescendants().OfType<TalkView>().Single().FindControl<ScrollViewer>("Thread")!;
    static Border Line(Window w) => w.GetVisualDescendants().OfType<TalkView>().Single().FindControl<Border>("Late")!;
    /// <summary>The line about an added game covers nothing of the thread.</summary>
    static void Apart(Window w) { if (Line(w) is { IsVisible: true } l) Assert.True(Y(w, l) + l.Bounds.Height <= Y(w, Thread_(w)), "the line covers the thread"); }
    static double Y(Window w, Control c) => c.TranslatePoint(default, w)!.Value.Y;
    static Control Bubble(Window w, TalkItem item) => w.GetVisualDescendants().OfType<TalkView>().Single().FindControl<ItemsControl>("Items")!.ContainerFromItem(item)!;
    static bool InView(Window w, TalkItem item) => Bubble(w, item).TranslatePoint(default, Thread_(w)) is { } p && p.Y >= -12 && p.Y + Bubble(w, item).Bounds.Height <= Thread_(w).Viewport.Height + 1;
    static void Click(Button b) { ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(b)).Invoke(); Pump(); }

    static Task Ui(Action test) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { test(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static void OpenOlder(MainViewModel vm) { vm.ToggleSessionCommand.Execute(vm.Talk.OfType<TalkSession>().Last()); Pump(); }

    static List<string> Times(MainViewModel vm) => [.. vm.Talk.OfType<TalkTake>().Select(t => t.Label!.When)];

    [Fact]
    public Task A_new_session_folds_the_one_before() => Ui(() =>
    {
        var e = new Evening();
        Shots(e.Vm, "session-01-last-night-still-open");
        Assert.Equal(["21:03", "21:11", "21:22", "21:34"], Times(e.Vm)); // open until the next one starts
        Assert.All(e.Vm.Talk.OfType<TalkTake>(), t => Assert.False(t.Old));
        e.Start();
        Shots(e.Vm, "session-02-new-one-starts");
        Assert.Empty(e.Vm.Talk.OfType<TalkTake>());
        Assert.Single(e.Vm.Talk.OfType<TalkOlder>());
        var pile = Assert.Single(e.Vm.Talk.OfType<TalkSession>());
        Assert.Equal(("Last night", "3 W · 1 L", "Last night, 3 W · 1 L"), (pile.Title, pile.Record, pile.Name));
        Assert.Equal([true, true, false, true], pile.Results.Select(d => d.Win));
        foreach (var g in Tonight) e.Save(g);
        Shots(e.Vm, "session-03-folded", scrolled: true);
        Assert.Equal(["20:07", "20:24", "20:33", "20:41", "20:52"], Times(e.Vm));
        OpenOlder(e.Vm);
        Shots(e.Vm, "session-04-older-open", scrolled: true);
        Assert.Equal([true, true, true, true, false, false, false, false, false], e.Vm.Talk.OfType<TalkTake>().Select(t => t.Old));
        Assert.True(e.Vm.Talk.OfType<TalkSummary>().Single().Old);
        e.Vm.ToggleOlderCommand.Execute(null);
        Shots(e.Vm, "session-05-further-back", scrolled: true);
        Assert.Equal([("Monday", "1 W · 2 L"), ("Tuesday", "1 W · 2 L"), ("Last night", "3 W · 1 L")], e.Vm.Talk.OfType<TalkSession>().Select(p => (p.Title, p.Record)));

        // The game closes: tonight is the last session, and it stays open, also in an app opened again.
        e.Now = On(17, 20, 58);
        e.Vm.GameRunning = false;
        Pump();
        Assert.Equal(5, e.Vm.Talk.OfType<TalkTake>().Count(t => !t.Old));
        var again = e.Again();
        Assert.Equal(["20:07", "20:24", "20:33", "20:41", "20:52"], Times(again));
        Assert.Equal("Last night", Assert.Single(again.Talk.OfType<TalkSession>()).Title);
    });

    [Fact]
    public Task With_nothing_older_there_is_no_button_for_it() => Ui(() =>
    {
        var e = new Evening(older: false);
        e.PlayTonight(3);
        Assert.DoesNotContain(e.Vm.Talk, t => t is TalkOlder or TalkSession);
        Shots(e.Vm, "empty-01-no-older-chat");
    });

    /// <summary>Two sessions of one day: each says when it started.</summary>
    [Fact]
    public Task Sessions_with_the_same_name_say_when_they_started() => Ui(() =>
    {
        var e = new Evening(older: false);
        foreach (var (start, game) in new[] { (On(17, 9, 0), On(17, 9, 12)), (On(17, 14, 30), On(17, 14, 41)), (On(17, 19, 58), On(17, 20, 7)) })
        {
            e.Now = start; e.Vm.GameRunning = true; Pump();
            e.Save((game, "3-1", "Good."));
            e.Now = game.AddMinutes(5); e.Vm.GameRunning = false; Pump();
        }
        e.Vm.OpenPiles();
        Assert.Equal(["Earlier today 09:00", "Earlier today 14:30"], e.Vm.Talk.OfType<TalkSession>().Select(p => p.Title));
        Assert.Equal(["09:12", "14:41", "20:07"], Times(e.Vm));
    });

    [Fact]
    public Task A_late_game_of_this_session_goes_between_its_neighbours() => Ui(() =>
    {
        foreach (var (size, width, height) in Sizes)
        {
            var e = new Evening();
            e.PlayTonight();
            var w = Open(e.Vm, width, height);
            e.Save(LateTonight, On(17, 20, 58));
            Assert.Equal(["20:07", "20:16", "20:24", "20:33", "20:41", "20:52"], Times(e.Vm));
            Keep(w, "late-tonight-01-added", size);
            Apart(w);
            // The line is there exactly when the bubble cannot be read where it stands.
            Assert.Equal(size != "full", Line(w).IsVisible); // his eyes under the last take need some of the room
            Assert.Equal(size != "full" ? "Loss 2–3 added at 20:16" : "", e.Vm.LateLine);
            if (e.Vm.HasLateLine)
            {
                e.Vm.ShowLateCommand.Execute(null);
                Pump();
                Keep(w, "late-tonight-02-shown", size);
            }
            Assert.True(InView(w, e.Vm.Talk.OfType<TalkTake>().Single(t => t.JustAdded)));
            Assert.False(Line(w).IsVisible || e.Vm.HasLateLine); // in sight: nothing to say about it
            w.Close();
        }
    });

    [Fact]
    public Task A_late_game_of_a_folded_session_leaves_it_folded_and_says_where_it_went() => Ui(() =>
    {
        foreach (var (size, width, height) in Sizes)
        {
            var e = new Evening();
            e.PlayTonight();
            var w = Open(e.Vm, width, height);
            e.Save(LateTuesday, On(17, 20, 58));
            Assert.Equal("Win 5–4 added to Tuesday", e.Vm.LateLine);
            Assert.DoesNotContain(e.Vm.Talk.OfType<TalkTake>(), t => t.JustAdded);
            Assert.Equal("1 new", e.Vm.Talk.OfType<TalkOlder>().Single().News); // its pile is behind this
            Keep(w, "late-older-01-folded", size);
            Assert.True(Line(w).IsVisible);
            Apart(w);
            e.Vm.ToggleOlderCommand.Execute(null);
            Pump();
            Assert.Equal(["", "1 new", ""], e.Vm.Talk.OfType<TalkSession>().Select(p => p.News));
            Assert.Equal("", e.Vm.Talk.OfType<TalkOlder>().Single().News);
            e.Vm.ToggleOlderCommand.Execute(null);
            Pump();
            e.Vm.ShowLateCommand.Execute(null);
            Pump();
            var late = e.Vm.Talk.OfType<TalkTake>().Single(t => t is { JustAdded: true, Old: true });
            Assert.Equal(["20:18", "20:29", "20:39", "20:53"], e.Vm.Talk.OfType<TalkTake>().Where(t => t.Old).Select(t => t.Label!.When));
            Assert.Equal("2 W · 2 L", e.Vm.Talk.OfType<TalkSession>().Single(p => p.Open).Record);
            Keep(w, "late-older-02-shown", size);
            Assert.True(InView(w, late));
            Assert.False(Line(w).IsVisible);
            w.Close();
        }
    });

    /// <summary>Regression: the last match of last night, saved before the first one of this session ended, went into the folded pile without a word:
    /// no game on file was played after it, so it did not count as late.</summary>
    [Fact]
    public Task The_last_game_of_the_last_session_says_where_it_went() => Ui(() =>
    {
        foreach (var (size, width, height) in (ReadOnlySpan<(string, double, double)>)[.. Sizes, ("wide", 1700, 900)])
        {
            var e = new Evening();
            e.Start();
            var w = Open(e.Vm, width, height);
            e.Save((On(16, 21, 36), "2-3", "Seven double commits. Let your mate have one."), On(17, 20, 5));
            Assert.Equal("Loss 2–3 added to last night", e.Vm.LateLine);
            Assert.Equal("1 new", e.Vm.Talk.OfType<TalkSession>().Single().News);
            Assert.Equal("3 W · 2 L", e.Vm.Talk.OfType<TalkSession>().Single().Record);
            Assert.Equal("Saved this session", e.Vm.SessionHeader); // the dashboard does not call it a game of this session either
            Keep(w, "late-last-01-folded", size);
            Assert.True(Line(w).IsVisible);
            Apart(w);
            e.Vm.ShowLateCommand.Execute(null);
            Pump();
            var late = e.Vm.Talk.OfType<TalkTake>().Single(t => t is { JustAdded: true, Old: true });
            Assert.Equal("21:36", late.Label!.When);
            Assert.True(InView(w, late));
            Assert.False(Line(w).IsVisible);
            Keep(w, "late-last-02-shown", size);
            e.Save(Tonight[0]); // the next one comes in as usual
            Assert.False(late.JustAdded || e.Vm.HasLateLine);
            w.Close();
        }
    });

    /// <summary>Regression: a game added while nobody could see the conversation had no line about it when the player came back.</summary>
    [Theory, InlineData("dashboard"), InlineData("hidden"), InlineData("minimized")]
    public Task The_line_waits_until_the_conversation_is_in_view(string away) => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        var w = Open(e.Vm, 960, 680);
        switch (away)
        {
            case "dashboard": e.Vm.DashboardOpen = true; break;
            case "hidden": w.Hide(); break;
            default: w.WindowState = WindowState.Minimized; break;
        }
        Pump();
        e.Save(LateTuesday, On(17, 20, 58));
        Assert.True(e.Vm.HasLateLine);
        e.Vm.DashboardOpen = false;
        w.Show(); w.WindowState = WindowState.Normal;
        Pump();
        Assert.True(Line(w).IsVisible);
        Apart(w);
        w.Close();
    });

    /// <summary>What is being read, and the button under the pointer, keep their place.</summary>
    [Fact]
    public Task The_reading_place_holds() => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        var w = Open(e.Vm, 960, 600);
        var reading = e.Vm.Talk.OfType<TalkTake>().ElementAt(3);
        Bubble(w, reading).BringIntoView();
        Thread_(w).Offset = Thread_(w).Offset.WithY(Thread_(w).Offset.Y - 30);
        Pump();
        var before = Y(w, Bubble(w, reading));
        e.Save(LateTonight, On(17, 20, 58)); // goes in above it, under a bubble that is cut off at the top
        Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);
        Assert.True(Line(w).IsVisible);
        Thread_(w).Offset = Thread_(w).Offset.WithY(Thread_(w).Offset.Y - 180); // scrolled up to it (his eyes are at the end, so it is further up): the line goes, and nothing jumps
        before += 180;
        Pump();
        Assert.False(Line(w).IsVisible);
        Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);

        // Open and fold: the session, then everything before it. The pressed button stays under the pointer.
        Thread_(w).Offset = default;
        Pump();
        foreach (var item in new TalkItem[] { e.Vm.Talk.OfType<TalkSession>().Last(), e.Vm.Talk.OfType<TalkOlder>().Single() })
            for (var i = 0; i < 2; i++)
            {
                Button Pressed() => Bubble(w, item).GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible);
                before = Y(w, Pressed());
                var count = e.Vm.Talk.Count;
                Click(Pressed());
                Assert.NotEqual(count, e.Vm.Talk.Count);
                Assert.Equal(before, Y(w, Pressed()), 1.0);
            }
        w.Close();
    });

    /// <summary>A late game's bubble comes in above what is being read, and then its take is written: three lines and a verdict's room taller.</summary>
    [Theory, InlineData(960), InlineData(720), InlineData(1024)]
    public Task The_reading_place_holds_while_a_late_take_is_written_above_it(double width) => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        var w = Open(e.Vm, width, 600);
        var reading = e.Vm.Talk.OfType<TalkTake>().ElementAt(3);
        Bubble(w, reading).BringIntoView();
        Thread_(w).Offset = Thread_(w).Offset.WithY(Thread_(w).Offset.Y - 30);
        Pump();
        Assert.True(Thread_(w).Offset.Y < Thread_(w).Extent.Height - Thread_(w).Viewport.Height - 2, "not scrolled back");
        var before = Y(w, Bubble(w, reading));
        var words = new TaskCompletionSource<string>();
        Action<string> says = _ => { };
        e.Writes = soFar => { says = soFar; return words.Task; };
        e.Save(LateTonight, On(17, 20, 58));
        Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);
        var late = e.Vm.Talk.OfType<TalkTake>().Single(t => t.Label!.When == "20:16");
        var text = string.Join(" ", Enumerable.Repeat("Three missed shots, all from your own half. Carry it over midfield first.", 4));
        says(text[..^30]);
        for (var i = 0; i < 200 && late.Text.Length < 100; i++) Pump();
        Assert.False(late.Ready);
        Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);
        words.SetResult(text);
        for (var i = 0; i < 200 && !late.Ready; i++) Pump();
        Pump();
        Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);
        w.Close();
    });

    /// <summary>At 720 wide, a game for a folded session while an earlier bubble is read: the line makes its room, and no word moves. At the end, the end stays.</summary>
    [Fact]
    public Task A_late_game_of_a_folded_session_moves_nothing_at_720() => Ui(() =>
    {
        foreach (var atEnd in (bool[])[false, true])
        {
            var e = new Evening();
            e.PlayTonight();
            var w = Open(e.Vm, 720, 680);
            var reading = atEnd ? e.Vm.Talk[^1] : e.Vm.Talk.OfType<TalkTake>().ElementAt(2);
            if (!atEnd) { Bubble(w, reading).BringIntoView(); Thread_(w).Offset = Thread_(w).Offset.WithY(Y(w, Bubble(w, reading)) - Y(w, Thread_(w)) + Thread_(w).Offset.Y - 60); }
            Pump();
            var before = Y(w, Bubble(w, reading));
            e.Save(LateTuesday, On(17, 20, 58));
            Assert.True(Line(w).IsVisible);
            Apart(w);
            Assert.Equal(before, Y(w, Bubble(w, reading)), 1.0);
            w.Close();
        }
    });

    /// <summary>A full conversation drops its oldest bubble for a new one. Who reads at the top stays there, and is not taken to the end.</summary>
    [Fact]
    public Task At_the_top_of_a_full_conversation_a_new_game_does_not_jump_to_the_end() => Ui(() =>
    {
        var e = new Evening(older: false);
        e.Start();
        for (var i = 0; i < 20; i++) e.Vm.Debriefs.Save(new QuestionDebrief(On(17, 20, i), $"Question {i}?", "Answer."));
        e.Save(Tonight[2]);
        var w = Open(e.Vm, 960, 600);
        Thread_(w).Offset = default;
        Pump();
        var (gone, next) = (e.Vm.Talk[0], e.Vm.Talk[1]);
        e.Save(Tonight[3]);
        Assert.DoesNotContain(gone, e.Vm.Talk);
        Assert.Contains(next, e.Vm.Talk);
        Assert.True(InView(w, next), "the thread jumped away from what was being read");
        w.Close();
    });

    /// <summary>An old game comes from the match history when a long conversation is full: it was just saved, so it is there and says where.</summary>
    [Fact]
    public Task A_late_game_is_not_lost_when_the_conversation_is_full() => Ui(() =>
    {
        var e = new Evening();
        for (var i = 0; i < 20; i++) e.Vm.Debriefs.Save(new QuestionDebrief(On(16, 22, i), $"Question {i}?", "Answer."));
        e.PlayTonight(1);
        e.Save(LateTuesday, On(17, 20, 58));
        Assert.Equal("Win 5–4 added to Tuesday", e.Vm.LateLine);
        e.Vm.ShowLateCommand.Execute(null);
        Assert.Contains(e.Vm.Talk.OfType<TalkTake>(), t => t.JustAdded);
    });

    /// <summary>The dashboard's list goes by when the games were played; one from another day has its day, and room for it.</summary>
    [Fact]
    public Task The_dashboards_list_shows_an_old_game_with_its_day() => Ui(() =>
    {
        foreach (var (size, width) in new[] { ("960", 960d), ("720", 720d), ("1024", 1024d) })
        {
            var e = new Evening();
            e.PlayTonight(2);
            e.Save(LateTuesday, On(17, 20, 58));
            e.Save(LateTonight, On(17, 20, 59));
            e.Vm.DashboardOpen = true;
            var w = Open(e.Vm, width, 1700);
            Assert.Equal(["20:24", "20:16", "20:07", "Tue 20:29"], e.Vm.Replays.Select(r => r.Time));
            Keep(w, "dashboard-old-game", size);
            var day = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Tue 20:29" && t.IsEffectivelyVisible);
            Assert.True(day.TextLayout.WidthIncludingTrailingWhitespace <= day.Bounds.Width + 0.5 && day.TextLayout.TextLines.Count == 1, "the day is cut off or wraps");
            var title = w.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == e.Vm.Replays[3].Title);
            Assert.True(day.TranslatePoint(new Point(day.Bounds.Width, 0), w)!.Value.X < title.TranslatePoint(default, w)!.Value.X, "the day runs into the result");
            w.Close();
        }
    });

    // ---- Beside the dashboard ----

    static Control Pane(Window w) => w.GetVisualDescendants().OfType<TalkView>().Single();
    /// <summary>Nothing of the conversation ends past its pane, and no line of text is cut.</summary>
    static void Fits(Window w, string stage)
    {
        var pane = Pane(w);
        foreach (var c in pane.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Border && c.IsEffectivelyVisible && c.Bounds.Width > 0))
            Assert.True(c.TranslatePoint(new Point(c.Bounds.Width, 0), pane)!.Value.X <= pane.Bounds.Width + 0.5, $"{stage}: {c} {(c as TextBlock)?.Text} ends past the pane");
        foreach (var t in pane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
            Assert.True(t.TextLayout.Width <= t.Bounds.Width + 1, $"{stage}: \"{t.Text}\" is cut off");
        ScreenshotTests.Keep(w, $"chat-beside-{stage}");
    }

    /// <summary>In a window of 1024 the conversation has 460: every part of it about sessions and added games fits there, and the line about one is right.</summary>
    [Fact]
    public Task Beside_the_dashboard_every_part_fits() => Ui(() =>
    {
        var e = new Evening();
        e.Start();
        var w = Open(e.Vm, 1024, 680);
        Assert.True(e.Vm.SideBySide);
        Assert.InRange(Pane(w).Bounds.Width, 400, 460);
        Fits(w, "01-new-session");
        foreach (var g in Tonight) e.Save(g);
        e.Save(LateTuesday, On(17, 20, 58));
        Assert.Equal("Win 5–4 added to Tuesday", e.Vm.LateLine);
        Assert.True(Line(w).IsVisible);
        Apart(w);
        Fits(w, "02-added-to-tuesday");
        Thread_(w).Offset = default;
        Pump();
        Fits(w, "03-older-has-one-new");
        e.Vm.ToggleOlderCommand.Execute(null);
        Pump();
        Thread_(w).Offset = default;
        Pump();
        Fits(w, "04-piles-one-new");
        e.Vm.ShowLateCommand.Execute(null);
        Pump();
        var late = e.Vm.Talk.OfType<TalkTake>().Single(t => t is { JustAdded: true, Old: true });
        Assert.True(InView(w, late));
        Assert.False(Line(w).IsVisible);
        Fits(w, "05-shown");
        w.MouseMove(Bubble(w, late).TranslatePoint(new Point(60, 30), w)!.Value); // its links take the place of what stands there
        Pump();
        Fits(w, "06-links-over-just-added");
        var label = Bubble(w, late).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Just added");
        Assert.Equal(0, label.Opacity);
        w.Close();
    });

    /// <summary>Two long sessions of today, so each name has its time: the results go under the name, and the pile stays in the pane.</summary>
    [Theory, InlineData(1024), InlineData(1440), InlineData(720)]
    public Task A_pile_with_many_games_does_not_run_out_of_its_pane(double width) => Ui(() =>
    {
        var e = new Evening(older: false);
        foreach (var hour in (int[])[8, 12])
        {
            e.Now = On(17, hour, 0); e.Vm.GameRunning = true; Pump();
            for (var i = 0; i < 12; i++) e.Save((On(17, hour, 9 * (i % 6) + 5).AddHours(i / 6), i % 3 == 0 ? "1-3" : "3-1", "Good."));
            e.Now = On(17, hour + 2, 5); e.Vm.GameRunning = false; Pump();
        }
        e.Start();
        e.Vm.ToggleOlderCommand.Execute(null); Pump();
        Assert.Equal([("Earlier today 08:00", "8 W · 4 L"), ("Earlier today 12:00", "8 W · 4 L")], e.Vm.Talk.OfType<TalkSession>().Select(p => (p.Title, p.Record)));
        e.Save((On(17, 9, 55), "10-4", "Late."), On(17, 19, 59)); // one of them has "1 new" as well
        Assert.Equal(["1 new", ""], e.Vm.Talk.OfType<TalkSession>().Select(p => p.News));
        var w = Open(e.Vm, width, 680);
        Fits(w, $"many-games-{width}");
        w.Close();
    });

    /// <summary>With the dashboard beside it the conversation is on screen: a late game that can be read where it stands needs no line, also right after the window got wide.</summary>
    [Fact]
    public Task Beside_the_dashboard_the_line_says_what_is_out_of_sight() => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        var w = Open(e.Vm, 1024, 1400);
        e.Save(LateTonight, On(17, 20, 58));
        Assert.True(InView(w, e.Vm.Talk.OfType<TalkTake>().Single(t => t.JustAdded)));
        Assert.False(e.Vm.HasLateLine || Line(w).IsVisible);
        w.Close();

        e = new Evening();
        e.PlayTonight();
        w = Open(e.Vm, 900, 1400);
        e.Vm.DashboardOpen = true;
        Pump();
        e.Save(LateTonight, On(17, 20, 58));
        Assert.True(e.Vm.HasLateLine); // nobody saw it yet
        w.Width = 1024;
        Pump();
        Assert.False(e.Vm.HasLateLine || Line(w).IsVisible);
        Assert.False(e.Vm.HasNews);
        w.Close();
    });

    /// <summary>At the newest line, a window that gets wider or narrower, also over the edge where the dashboard comes beside, still shows the newest line.</summary>
    [Theory, InlineData(720, 960), InlineData(960, 720), InlineData(1100, 900), InlineData(900, 1100), InlineData(960, 1440), InlineData(1440, 960)]
    public Task The_newest_line_stays_in_sight_when_the_window_is_resized(double from, double to) => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        e.Vm.OpenPiles(); // a thread much longer than the window
        var w = Open(e.Vm, from, 600);
        var thread = Thread_(w);
        double Below() => thread.Extent.Height - thread.Viewport.Height - thread.Offset.Y;
        thread.ScrollToEnd();
        Pump();
        Assert.Equal(0, Below(), 1.0);
        w.Width = to;
        Pump();
        Assert.Equal(0, Below(), 1.0);
        w.Close();
    });

    /// <summary>Scrolled back, what is being read stays where it is in the window when that gets wider or narrower, and when it gets its old width back.</summary>
    [Theory, InlineData(1023, 1024), InlineData(1024, 1023), InlineData(900, 1100), InlineData(1100, 900), InlineData(960, 1440), InlineData(1440, 960), InlineData(960, 720), InlineData(720, 960)]
    public Task The_reading_place_holds_when_the_window_is_resized(double from, double to) => Ui(() =>
    {
        var e = new Evening();
        e.PlayTonight();
        e.Vm.OpenPiles();
        var w = Open(e.Vm, from, 600);
        var thread = Thread_(w);
        var reading = e.Vm.Talk.OfType<TalkTake>().ElementAt(6);
        thread.Offset = thread.Offset.WithY(thread.Offset.Y + Y(w, Bubble(w, reading)) - Y(w, thread) - 40);
        Pump();
        // The first whole bubble in sight.
        var first = e.Vm.Talk.First(t => Y(w, Bubble(w, t)) >= Y(w, thread));
        var before = Y(w, Bubble(w, first));
        w.Width = to;
        Pump();
        Assert.Equal(before, Y(w, Bubble(w, first)), 1.0);
        Assert.True(thread.Offset.Y < thread.Extent.Height - thread.Viewport.Height - 2, "not scrolled back");
        w.Width = from;
        Pump();
        Assert.Equal(before, Y(w, Bubble(w, first)), 1.0);
        w.Close();
    });
}
