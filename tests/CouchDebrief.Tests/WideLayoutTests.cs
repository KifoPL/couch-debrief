using System.Globalization;
using Avalonia;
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

namespace CouchDebrief.Tests;

/// <summary>The conversation and the dashboard side by side: when, how each gets its place, and that one column stays what it was.</summary>
[Collection(HeadlessUi.Name)]
public class WideLayoutTests
{
    const double From = MainWindow.WideFrom;
    static readonly Settings One = AskFixture.WithKey with { OneColumn = true };

    static Task Still(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Settle(Window w) { for (var i = 0; i < 4; i++) { Pump(); w.UpdateLayout(); } }
    static MainWindow Open(MainViewModel vm, double width, double height = 800)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show(); w.Activate(); Settle(w);
        return w;
    }
    static void Resize(Window w, double width) { w.Width = width; Settle(w); }

    static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    static TalkView Talk(Window w) => Named<TalkView>(w, "TalkPane");
    static ScrollViewer Board(Window w) => Named<ScrollViewer>(w, "Scroll");
    static (bool Talk, bool Board, bool Switch) Views(Window w) => (Talk(w).IsEffectivelyVisible, Board(w).IsEffectivelyVisible, Named<Button>(w, "Switch").IsEffectivelyVisible);
    static IEnumerable<T> Seen<T>(Visual v) where T : Control => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0);
    static Rect Place(Control c, Visual on) => new(c.TranslatePoint(default, on)!.Value, c.Bounds.Size);
    static bool Is(Control c, params string[] classes) => classes.Any(c.Classes.Contains);

    /// <summary>13 games in one evening, with goals against in every loss and overtime in the last.</summary>
    static MainViewModel Evening(Settings? settings = null)
    {
        static ConcededMoment At(int t, int y, int boost, bool last) => new(t, new(t, y, 2300, boost, last, -4400), true, StartFrame: t * 30);
        var games = Enumerable.Range(0, 13).Select(i => AskFixture.Game(AskFixture.Now.AddMinutes(-12 * (13 - i)), i % 3 != 2, i % 3 != 2 ? "3-1" : "1-4", i % 3 != 2 ? 2 : 6, 3, 1, 10, 22, 11,
            i % 3 != 2 ? [At(188, -3100, 34, false)] : [At(41, -620, 8, true), At(133, 3120, 62, false), At(214, -4900, 12, true), At(297, -2600, 0, false)]) with { Overtime = i == 12 }).ToList();
        var clock = AskFixture.Now.AddHours(-3);
        var vm = new MainViewModel(settings ?? AskFixture.WithKey)
        {
            History = AskFixture.Vm(saved: false).History, HistoryRead = true, Clock = () => clock, Debriefs = new InMemoryDebriefStore(), PlaySessions = [new(games[0].Played().AddMinutes(-2), AskFixture.Now)],
            Analyze = (i, _) => Task.FromResult<RocketLeagueMetrics?>(games[int.Parse(i, CultureInfo.InvariantCulture)]),
            AskCoach = (g, _, _) => Task.FromResult(g.Result == "W" ? "You two hardly ever went for the same ball in this one. Keep calling it that early." : "6 double commits is a lot of you two going for the same ball. Call it before you go."),
            AskSession = (_, _, _) => Task.FromResult("Nine wins, four losses. The double commits are all in the losses. Call it before you go."),
        };
        vm.Refresh();
        vm.GameRunning = true;
        for (var i = 0; i < games.Count; i++)
        {
            clock = games[i].Played().AddMinutes(6);
            var saving = vm.OnReplaySaved(i.ToString(CultureInfo.InvariantCulture));
            while (!saving.IsCompleted) { Pump(); Thread.Yield(); }
        }
        clock = AskFixture.Now;
        vm.GameRunning = false;
        vm.Refresh();
        for (var i = 0; i < 400 && vm.SummaryState == TakeState.Pending; i++) { Pump(); Thread.Sleep(2); }
        return vm;
    }
    static MainViewModel Games(Settings? settings = null) => AskFixture.Vm(settings: settings, pump: Pump);
    static MainViewModel Modes(int? pick = null)
    {
        var vm = new MainViewModel(AskFixture.WithKey) { History = DashboardFixture.MixedHistory(AskFixture.Now), HistoryRead = true, Clock = () => AskFixture.Now };
        vm.Refresh();
        if (pick is { } mode) vm.PickModeCommand.Execute(mode);
        return vm;
    }

    // ---- When ----

    [Fact]
    public Task Both_views_show_from_1024_on() => Still(() =>
    {
        Assert.Equal(1024, From);
        var w = Open(Games(), From - 1);
        Assert.Equal((true, false, true), Views(w));
        Resize(w, From);
        Assert.Equal((true, true, false), Views(w));
        Assert.True(Place(Talk(w), w).Right <= Place(Board(w), w).Left, "the conversation is not on the left");
        Resize(w, From - 1);
        Assert.Equal((true, false, true), Views(w));
        w.Close();
    });

    [Theory, InlineData(1024), InlineData(1440), InlineData(3413)]
    public Task Switched_off_it_is_one_column_at_every_width(double width) => Still(() =>
    {
        var vm = Games(One);
        var w = Open(vm, width);
        Assert.Equal((true, false, true), Views(w));
        Assert.Equal(860, Talk(w).Bounds.Width);
        vm.DashboardOpen = true; Settle(w);
        Assert.Equal((false, true, true), Views(w));
        Assert.Equal(880, Named<StackPanel>(w, "Board").Bounds.Width);
        w.Close();
    });

    /// <summary>As Save in Settings does it: no restart, and the open view stays the open view.</summary>
    [Fact]
    public Task The_setting_applies_at_once() => Still(() =>
    {
        var vm = Games();
        var w = Open(vm, 1440);
        vm.DashboardOpen = true;
        vm.Settings = vm.Settings with { OneColumn = true }; Settle(w);
        Assert.Equal((false, true, true), Views(w));
        vm.Settings = vm.Settings with { OneColumn = false }; Settle(w);
        Assert.Equal((true, true, false), Views(w));
        Assert.True(vm.DashboardOpen);
        w.Close();
    });

    [Theory, InlineData(false), InlineData(true)]
    public Task Narrower_again_the_view_that_was_open_is_back(bool dashboard) => Still(() =>
    {
        var vm = Games();
        var w = Open(vm, 960);
        vm.DashboardOpen = dashboard; Settle(w);
        var before = Views(w);
        Resize(w, 1440);
        Assert.Equal((true, true, false), Views(w));
        Assert.Equal(dashboard, vm.DashboardOpen);
        Resize(w, 960);
        Assert.Equal(before, Views(w));
        Assert.Equal((!dashboard, dashboard, true), before);
        w.Close();
    });

    /// <summary>Nothing of the wide layout stays behind: every control is where a window that was never wide has it.</summary>
    [Theory, InlineData(1023, false), InlineData(1023, true), InlineData(720, false), InlineData(720, true)]
    public Task One_column_is_the_same_after_a_wide_window(double width, bool dashboard) => Still(() =>
    {
        static List<string> All(Window w) => [.. Seen<Control>(w).Where(c => c.FindAncestorOfType<CouchDebrief.App.John.JohnView>() is null && c is not Avalonia.Svg.Skia.Svg)
            .Select(c => $"{c.GetType().Name} {(c as TextBlock)?.Text} {Place(c, w)}")];
        var (fresh, used) = (Evening(), Evening());
        fresh.DashboardOpen = used.DashboardOpen = dashboard;
        var (a, b) = (Open(fresh, width), Open(used, 1440));
        Resize(b, 2560); Resize(b, width);
        // The reading place can differ by the way there; the layout cannot.
        foreach (var w in (Window[])[a, b]) foreach (var s in Seen<ScrollViewer>(w)) s.Offset = default;
        Settle(a); Settle(b);
        Assert.Equal(All(a), All(b));
        if (dashboard) Assert.Equal(5 * 29, Named<ItemsControl>(a, "Dots").MaxWidth); // the results of tonight wrap after five
        a.Close(); b.Close();
    });

    /// <summary>Big text leaves the content less of the window than its width says.</summary>
    [Fact]
    public Task Text_scaling_moves_the_breakpoint() => Still(() =>
    {
        var w = new MainWindow { DataContext = Games(), Width = 960, Height = 680 };
        CouchDebrief.App.Accessibility.ScaleText(w, 1.5);
        w.Width = From * 1.5 - 2; w.Show(); w.Activate(); Settle(w);
        Assert.Equal((true, false, true), Views(w));
        Resize(w, From * 1.5 + 2);
        Assert.Equal((true, true, false), Views(w));
        w.Close();
    });

    // ---- What is where ----

    [Theory, InlineData(1024, 460, 1), InlineData(1440, 648, 1), InlineData(1920, 864, 2), InlineData(2560, 1090, 2), InlineData(3413, 1297, 3)]
    public Task The_conversation_has_its_share_and_the_cards_their_rows(double width, double talk, int across) => Still(() =>
    {
        var vm = Evening();
        var w = Open(vm, width);
        Assert.Equal(talk, Place(Board(w), w).Left);
        var board = Named<StackPanel>(w, "Board");
        Assert.True(Place(board.Children.OfType<NumbersPanel>().Single(), board).Bottom <= Place(Named<StackPanel>(w, "Session"), board).Top); // the session under the statistics
        var grid = board.GetVisualDescendants().OfType<CardGrid>().Single();
        Assert.Equal(vm.Replays, grid.Children.Select(c => c.DataContext)); // newest first
        var places = grid.Children.Select(c => c.Bounds).ToList();
        Assert.Equal(across, places.TakeWhile(p => p.Y == places[0].Y).Count());
        Assert.Equal(places, places.OrderBy(p => p.Y).ThenBy(p => p.X)); // row by row
        w.Close();
    });

    [Theory, InlineData(967, 1), InlineData(968, 2), InlineData(1455, 2), InlineData(1456, 3), InlineData(2200, 3)]
    public Task Cards_go_in_rows_where_they_keep_a_readable_width(double width, int across) => Still(() =>
    {
        var grid = new CardGrid();
        for (var i = 0; i < 4; i++) grid.Children.Add(new Border { Height = i == 1 ? 300 : 90 });
        grid.Measure(new(width, double.PositiveInfinity)); grid.Arrange(new(grid.DesiredSize));
        Assert.Equal(across, grid.Children.Count(c => c.Bounds.Y == 0));
        Assert.Equal(grid.Children.Max(c => c.Bounds.Bottom), grid.DesiredSize.Height);
    });

    static Rect Card(Window w, string label) => Place(Seen<TextBlock>(w).Single(t => t.Text == label && Is(t, "label")).FindAncestorOfType<Border>()!, w);

    [Fact]
    public Task The_statistics_stack_where_there_is_little_room() => Still(() =>
    {
        var vm = Modes();
        var w = Open(vm, From, 2000);
        var numbers = w.GetVisualDescendants().OfType<NumbersPanel>().Single();
        Assert.True(numbers.Bounds.Width < NumbersPanel.PairsFrom);
        Assert.Equal(numbers.Bounds.Width, Card(w, "Win rate").Width);
        Assert.Equal(numbers.Bounds.Width, Card(w, "Per match").Width);
        Assert.Equal(Card(w, "Played today").Top, Card(w, "Teammate left early").Top);
        Assert.Equal(Place(numbers, w).Left, Place(Named<StackPanel>(w, "Pills"), w).Left); // both sets of pills under their heading
        vm.PickModeCommand.Execute(1); Settle(w);
        Assert.Equal(numbers.Bounds.Width, Card(w, "Played today").Width);

        vm.PickModeCommand.Execute(2);
        Resize(w, 1440);
        Assert.Equal(Card(w, "Win rate").Top, Card(w, "Played today").Top);
        Assert.Equal(Card(w, "Per match").Top, Card(w, "Teammate left early").Top);
        Resize(w, 2560);
        Assert.Equal(Card(w, "Win rate").Top, Card(w, "Wins vs losses").Top);
        Assert.Equal(Card(w, "Per match").Bottom, Card(w, "Wins vs losses").Bottom);
        w.Close();
    });

    [Fact]
    public Task Tonights_results_stay_on_one_row() => Still(() =>
    {
        var vm = Evening();
        Assert.Equal(13, vm.SummaryDots.Count);
        var w = Open(vm, From);
        for (var width = From; width <= 3413; width += width < 1500 ? 20 : 150)
        {
            Resize(w, width);
            var (dots, line) = (Named<ItemsControl>(w, "Dots"), Named<StackPanel>(w, "StripLine"));
            Assert.Single(dots.GetRealizedContainers().Select(c => c.Bounds.Y).Distinct());
            Assert.True(line.Bounds.Width >= 220, $"{width}: the line has {line.Bounds.Width}");
            Assert.False(dots.Bounds.Intersects(line.Bounds), $"{width}: the line is over the results");
        }
        Resize(w, From);
        Assert.True(Named<StackPanel>(w, "StripLine").Bounds.Y >= Named<ItemsControl>(w, "Dots").Bounds.Bottom); // under them
        w.Close();
    });

    // ---- One thing once ----

    [Theory, InlineData(1024), InlineData(2560)]
    public Task His_words_and_the_way_to_a_key_show_once(double width) => Still(() =>
    {
        var vm = Games();
        var w = Open(vm, width, 2400);
        var take = vm.Latest!.Take;
        Assert.Contains(Seen<Control>(Talk(w)), c => (c as TextBlock)?.Text?.Contains(take) == true || AutomationProperties.GetName(c)?.Contains(take) == true);
        Assert.DoesNotContain(Seen<TextBlock>(Board(w)), t => t.Text?.Contains(take) == true);
        Assert.DoesNotContain(Seen<Button>(Board(w)), b => b.Content as string == "Save as image");
        Resize(w, 960);
        vm.DashboardOpen = true; Settle(w);
        Assert.Contains(Seen<TextBlock>(Board(w)), t => t.Text?.Contains(take) == true); // in one column the card says them, as before
        w.Close();

        var quiet = Games(new Settings { SaveReminderAsked = true });
        var q = Open(quiet, width, 2400);
        Assert.Equal((true, true, false), Views(q));
        static void SetUp(Visual v) => Assert.Contains(Seen<Button>(v), b => b.Content as string == "Set up the coach");
        SetUp(Talk(q));
        Assert.DoesNotContain(Seen<Button>(Board(q)), b => b.Content as string == "Set up the coach");
        Resize(q, 960);
        quiet.DashboardOpen = true; Settle(q);
        SetUp(Board(q));
        q.Close();
    });

    [Fact]
    public Task Before_the_first_game_the_greeting_is_alone() => Still(() =>
    {
        var vm = AskFixture.Vm(games: false);
        var w = Open(vm, 1440);
        Assert.Equal((true, false, false), Views(w));
        Assert.Equal(w.Bounds.Width / 2, Place(Talk(w), w).Center.X, 1.0);
        vm.History.Add(AskFixture.Tonight[0], AskFixture.Now.ToUniversalTime());
        vm.Refresh(); Settle(w);
        Assert.Equal((true, true, false), Views(w)); // the first game brings the dashboard
        w.Close();
    });

    [Fact]
    public Task The_header_has_settings_only() => Still(() =>
    {
        var vm = GoalFixture.Running(played: 8);
        var w = Open(vm, From - 1);
        List<string?> Header() => [.. Seen<Button>(Named<Grid>(w, "Corner")).Select(b => AutomationProperties.GetName(b) ?? b.Content as string)];
        Assert.Equal([vm.GoalLine, "Show the dashboard", "Settings"], Header());
        Resize(w, From);
        Assert.Equal(["Settings"], Header());
        w.Close();
    });

    // ---- Using it ----

    [Theory, InlineData(1024), InlineData(2560)]
    public Task Each_view_scrolls_on_its_own(double width) => Still(() =>
    {
        var w = Open(Evening(), width, 720);
        var (talk, board) = (Named<ScrollViewer>(w, "Thread"), Board(w));
        var end = talk.Offset.Y;
        Assert.True(end > 0 && board.Offset.Y == 0);
        w.MouseWheel(new(width * 0.8, 430), new(0, -3)); Settle(w);
        Assert.Equal(end, talk.Offset.Y);
        var at = board.Offset.Y;
        Assert.True(at > 0);
        w.MouseWheel(new(width * 0.25, 430), new(0, 3)); Settle(w);
        Assert.True(talk.Offset.Y < end);
        Assert.Equal(at, board.Offset.Y);
        w.MouseWheel(new(width * 0.25, 430), new(0, -500)); Settle(w); // past the end it is not handed on
        Assert.Equal((end, at), (talk.Offset.Y, board.Offset.Y));
        w.Close();
    });

    [Fact]
    public Task Goals_against_open_on_the_right_and_the_open_view_stays() => Still(() =>
    {
        var vm = Evening();
        var w = Open(vm, 1440, 900);
        vm.SeeConcededCommand.Execute(null); Settle(w);
        Assert.False(vm.DashboardOpen);
        Assert.True(vm.Latest!.ConcededOpen);
        var card = Seen<Border>(Board(w)).First(b => Is(b, "cushion") && b.DataContext == vm.Latest);
        Assert.InRange(Place(card, Board(w)).Top, 0, Board(w).Bounds.Height - 40);
        Assert.Equal(vm.Latest, (w.FocusManager!.GetFocusedElement() as Control)?.DataContext);
        Resize(w, 960);
        Assert.Equal((true, false, true), Views(w));
        w.Close();
    });

    /// <summary>What he says while both show is seen: no mark waits on the way back.</summary>
    [Fact]
    public Task What_was_said_side_by_side_is_not_news() => Still(() =>
    {
        var vm = Games();
        vm.DashboardOpen = true;
        var w = Open(vm, 1440);
        vm.Question = AskFixture.OnMe; vm.SendQuestionCommand.Execute(null);
        for (var i = 0; i < 400 && vm.Turn is { Pending: true }; i++) { Pump(); Thread.Sleep(2); }
        Assert.Contains(vm.Talk, t => t is TalkAnswer { Ready: true });
        Resize(w, 960);
        Assert.Equal((false, true, true), Views(w));
        Assert.False(vm.HasNews);
        w.Close();
    });

    [Fact]
    public Task Tab_goes_from_the_header_through_the_conversation_to_the_dashboard() => Still(() =>
    {
        var w = Open(Games(), 1440, 900);
        Named<Grid>(w, "Corner").GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Settings").Focus(NavigationMethod.Tab);
        var parts = new List<string>();
        for (var i = 0; i < 60; i++)
        {
            var on = (Control)w.FocusManager!.GetFocusedElement()!;
            var part = Talk(w).IsVisualAncestorOf(on) ? "conversation" : Board(w).IsVisualAncestorOf(on) ? "dashboard" : "header";
            if (part == "header" && parts.Count > 1) break;
            if (parts.LastOrDefault() != part) parts.Add(part);
            Assert.True(!string.IsNullOrEmpty(AutomationProperties.GetName(on)) || on is ContentControl { Content: string }, $"{on.GetType().Name} in the {part} has no name");
            w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); w.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None); Settle(w);
        }
        Assert.Equal(["header", "conversation", "dashboard"], parts);
        w.Close();
    });

    [Theory, InlineData(false), InlineData(true)]
    public Task In_a_narrow_chat_the_links_take_the_place_of_the_time(bool keyboard) => Still(() =>
    {
        var vm = Evening();
        var w = Open(vm, From, 720);
        foreach (var take in vm.Talk.OfType<TalkTake>().Where(t => t.LinksBeside).ToList())
        {
            var bubble = w.GetVisualDescendants().OfType<Border>().Single(b => Is(b, "bubble") && b.DataContext == take);
            bubble.BringIntoView(); Settle(w);
            var links = bubble.GetVisualDescendants().OfType<StackPanel>().Single(s => Is(s, "beside"));
            var head = (Grid)links.Parent!;
            var time = Seen<TextBlock>(head).Single(t => Is(t, "when"));
            w.MouseMove(new(1, 1)); Settle(w);
            Assert.Equal((0, 1), (links.Opacity, time.Opacity));
            if (keyboard) links.Children[0].Focus(NavigationMethod.Tab);
            else w.MouseMove(bubble.TranslatePoint(new(40, bubble.Bounds.Height - 16), w)!.Value);
            Settle(w);
            Assert.Equal((1, 0), (links.Opacity, time.Opacity));
            foreach (var t in Seen<TextBlock>(head).Where(t => t != time && !links.IsVisualAncestorOf(t)))
                Assert.True(Place(t, w).Right <= Place(links, w).Left, $"the links lie over \"{t.Text}\"");
        }
        w.Close();
    });

    /// <summary>The field scrolls sideways for what is typed; the hint in it must end inside the field instead.</summary>
    [Theory]
    [InlineData("Maximiliana-Alexandra-Jo", 1024, false, true), InlineData("Maximiliana-Alexandra-Jo", 2560, false, false), InlineData("", 1024, false, false)]
    [InlineData("Maximiliana-Alexandra-Jo Maximiliana-Alexandra-Jo Maximiliana-Alexandra-Jo", 720, true, true), InlineData("", 720, true, false)]
    public Task A_hint_that_does_not_fit_ends_in_an_ellipsis(string name, double width, bool oneColumn, bool cut) => Still(() =>
    {
        var vm = Games(AskFixture.WithKey with { CoachFirstName = name, OneColumn = oneColumn });
        var w = Open(vm, width);
        var box = Named<TextBox>(w, "Box");
        var hint = Seen<TextBlock>(box).Single(t => t.Text == vm.AskHint);
        Assert.Equal(cut, hint.TextLayout.TextLines.Single().HasCollapsed);
        Assert.True(Place(hint, w).Right <= Place(Seen<Button>(box).Single(), w).Left, "the hint runs under the arrow");
        Assert.True(hint.TextLayout.Width <= hint.Bounds.Width + 0.5, "the hint is clipped");
        Assert.Equal(vm.AskHint, AutomationProperties.GetName(box)); // a screen reader gets all of it
        vm.Question = "Who?"; Settle(w);
        Assert.False(hint.IsEffectivelyVisible);
        w.Close();
    });

    // ---- Every width ----

    static readonly string[] StateNames = ["evening", "goals against", "modes", "1v1", "goal", "goal choices", "goal ending", "no ai", "first questions", "reminder"];
    public static TheoryData<string> States => [.. StateNames];

    static MainViewModel Make(string state)
    {
        var vm = state switch
        {
            "evening" or "goals against" => Evening(),
            "modes" => Modes(),
            "1v1" => Modes(1),
            "goal" or "goal ending" => GoalFixture.Running(played: 8),
            "no ai" => Games(new Settings { SaveReminderAsked = true }),
            "first questions" => Games(AskFixture.WithKey with { StartupAsked = false }),
            _ => Games(state == "reminder" ? AskFixture.WithKey with { SaveReminderAsked = false } : null),
        };
        if (state == "goals against") vm.SeeConcededCommand.Execute(null);
        if (state == "goal choices") vm.ChooseGoalCommand.Execute(null);
        if (state == "goal ending") vm.AskEndGoalCommand.Execute(null);
        // The offer of a goal goes first; here the card itself has to show.
        if (state == "reminder") vm.DeclineGoalCommand.Execute(null);
        return vm;
    }

    [Theory, MemberData(nameof(States))]
    public Task Nothing_is_clipped_or_overlaps_at_any_width(string state) => Still(() =>
    {
        var vm = Make(state);
        if (state == "first questions") Assert.True(vm.AskStartup);
        if (state == "reminder") Assert.True(vm.ReminderAsCard);
        var w = Open(vm, From, 3200);
        var problems = new List<string>();
        for (var width = From; width <= 3413; width += width < 1500 ? 12 : width < 2540 ? 52 : 97)
        {
            Resize(w, width);
            Assert.Equal((true, true, false), Views(w));
            problems.AddRange(Problems(w).Select(p => $"{width}: {p}"));
        }
        w.Close();
        Assert.Empty(problems);
    });

    static IEnumerable<string> Problems(Window w)
    {
        foreach (var t in Seen<TextBlock>(w).Where(t => t.Text?.Length > 0))
        {
            var place = Place(t, w);
            if (place.Right > w.Width + 0.5 || place.Left < 0) yield return $"\"{t.Text}\" runs out of the window";
            if (t.Bounds.Height < t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - 0.5 || t.Bounds.Width < t.DesiredSize.Width - t.Margin.Left - t.Margin.Right - 0.5) yield return $"\"{t.Text}\" is clipped";
            if (t.TextLayout.TextLines.Any(l => l.HasCollapsed)) yield return $"\"{t.Text}\" is cut short";
            if (t.TextWrapping != TextWrapping.NoWrap && t.TextLayout.TextLines.Max(l => l.Length) is > 120 and var line) yield return $"\"{t.Text}\" has a line of {line}";
        }
        static bool IsCard(Border b) => Is(b, "cushion", "fix", "bubble");
        foreach (var c in Seen<Control>(w).Where(c => c is TextBlock or Button or RadioButton || Is(c, "dot")))
            if (c.GetVisualAncestors().OfType<Border>().FirstOrDefault(IsCard) is { } card && Place(c, card) is var p && (p.Right > card.Bounds.Width - 6 || p.Left < 2 || p.Bottom > card.Bounds.Height))
                yield return $"{(c as TextBlock)?.Text ?? c.GetType().Name} sticks out of its card";
        // Two texts never share a spot, except the time a bubble's links take the place of.
        var cards = Seen<Border>(w).Where(IsCard).Select(b => Place(b, w).Deflate(0.5)).ToList();
        for (var i = 0; i < cards.Count; i++)
            for (var j = i + 1; j < cards.Count; j++)
                if (cards[i].Intersects(cards[j]) && !cards[i].Contains(cards[j])) yield return $"two cards overlap at {cards[j]}";
        foreach (var s in Seen<ScrollViewer>(w).Where(s => s.Name is "Scroll" or "Thread"))
        {
            if (s.Extent.Width > s.Viewport.Width + 0.5) yield return $"{s.Name} scrolls sideways";
            var texts = Seen<TextBlock>(s).Where(t => !t.GetVisualAncestors().OfType<Control>().Any(a => a.Opacity == 0) && t.Text?.Length > 0).Select(t => (t.Text, At: Place(t, w).Deflate(1))).ToList();
            for (var i = 0; i < texts.Count; i++)
                for (var j = i + 1; j < texts.Count; j++)
                    if (texts[i].At.Intersects(texts[j].At)) yield return $"\"{texts[i].Text}\" and \"{texts[j].Text}\" overlap";
        }
    }

    /// <summary>The pictures for a look by eye, at the sizes the design was approved at.</summary>
    [Fact]
    public Task The_wide_window_renders() => Still(() =>
    {
        foreach (var (width, height) in new[] { (1024.0, 720.0), (1440.0, 900.0), (2560.0, 1392.0) })
            foreach (var state in StateNames)
            {
                var w = Open(Make(state), width, height);
                ScreenshotTests.Keep(w, $"wide-{state.Replace(' ', '-')}-{width:0}x{height:0}");
                w.Close();
            }
    });
}

static class PlayedGames { public static DateTime Played(this RocketLeagueMetrics game) => Dashboard.PlayedAt(game)!.Value; }
