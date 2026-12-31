using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.AskFixture;

namespace CouchDebrief.Tests;

/// <summary>Attacks on the questions to the coach (issue #109): races, odd text, odd games, focus and fonts.</summary>
[Collection(HeadlessUi.Name)]
public class AskJohnAttackTests
{
    static void Send(MainViewModel vm, string q) { vm.Question = q; vm.SendQuestionCommand.Execute(null); }
    static JsonNode Data(AskFacts f) => JsonNode.Parse(CoachPrompt.BuildAsk(f, [], "q", "John").User)!["data"]!;
    static void Settle(Window w) { for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }
    static TextBox Box(Window w) => w.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "Box");
    static MainWindow Open(MainViewModel vm, double width = 960, double height = 680)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show(); w.Activate(); Settle(w);
        return w;
    }
    static Task Still(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); } finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
    static MainViewModel Shown(bool running = false) => Vm(running, pump: () => Dispatcher.UIThread.RunJobs());

    [Fact]
    public void Half_an_emoji_in_the_question_still_makes_a_prompt()
    {
        var question = new string('a', 299) + "\ud83d"; // 300 characters, cut in the middle of an emoji
        var e = Record.Exception(() => CoachPrompt.BuildAsk(Vm().Facts(), [], question, "John"));
        Assert.Null(e);
    }

    /// <summary>The same through the real client: the player sees an answer, not "Couldn't reach the AI." with a "Try again" that never can.</summary>
    [Fact]
    public void A_question_cut_in_an_emoji_gets_its_answer()
    {
        var calls = 0;
        var vm = Vm();
        vm.AskQuestion = (q, e, _, ct) => CoachClient.AskQuestionAsync(null!, new Settings { UseCopilot = true }, null, vm.Facts(), e, q, ct, (_, _, _, _) => { calls++; return Task.FromResult("ok"); });
        Send(vm, new string('a', 299) + "\ud83d");
        Assert.True(SpinWait.SpinUntil(() => !vm.Turn!.Pending, 5000));
        if (vm.Turn!.Problem) vm.Press();
        Assert.Equal(("", "ok", 1), (vm.Turn.Note, vm.Turn.Answer, calls));
    }

    /// <summary>What the field really does with an emoji at its limit.</summary>
    [Fact]
    public Task The_field_never_holds_half_an_emoji() => Still(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        Box(w).Focus();
        w.KeyTextInput(new string('a', 299)); Settle(w);
        w.KeyTextInput("\U0001F600"); Settle(w);
        var typed = vm.Question;
        Box(w).Text = "";
        w.KeyTextInput(new string('a', 299) + "\U0001F600"); Settle(w); // as pasted
        var pasted = vm.Question;
        Box(w).Text = "";
        foreach (var part in new[] { new string('a', 299), "\ud83d", "\ude00" }) { w.KeyTextInput(part); Settle(w); }
        Assert.Equal(new string('a', 299), vm.Question); // no room for the second half: no first half either
        Box(w).Text = new string('a', 299) + "\ud83d"; Settle(w);
        Assert.Equal((299, 299), (typed.Length, Box(w).Text!.Length)); // the field shows what will be sent
        w.Close();
        Assert.DoesNotContain(typed.EnumerateRunes(), r => r == Rune.ReplacementChar);
        Assert.DoesNotContain(pasted.EnumerateRunes(), r => r == Rune.ReplacementChar);
    });

    [Fact]
    public void Ask_again_while_waiting()
    {
        var wait = new TaskCompletionSource<string>();
        var asked = new List<(string Q, int Earlier)>();
        var vm = Vm();
        vm.AskQuestion = (q, e, _, _) => { asked.Add((q, e.Count)); return asked.Count == 1 ? wait.Task : Task.FromResult("second"); };
        Send(vm, "one");
        Send(vm, "two");
        Assert.Single(asked); // one at a time
        Assert.Equal("two", vm.Question); // typed text is kept
        wait.SetResult("first");
        Assert.True(SpinWait.SpinUntil(() => vm.SendQuestionCommand.CanExecute(null), 5000));
        Assert.Equal("first", vm.Newest().Text); // it was paid for
        vm.SendQuestionCommand.Execute(null);
        Assert.Equal([("one", 0), ("two", 1)], asked);
        Assert.Equal((true, "second"), (vm.TalkOpen, vm.Turn!.Answer));
    }

    /// <summary>An answer that comes in behind the dashboard must be reachable: it was paid for.</summary>
    [Fact]
    public Task An_answer_that_came_behind_the_dashboard_can_be_reached() => Still(() =>
    {
        var wait = new TaskCompletionSource<string>();
        var vm = Shown();
        vm.AskQuestion = (_, _, _, _) => wait.Task;
        var w = Open(vm);
        Send(vm, "one"); Settle(w);
        vm.DashboardOpen = true; Settle(w);
        wait.SetResult("the paid answer"); Settle(w);
        Assert.True(vm.HasNews);
        vm.DashboardOpen = false; Settle(w);
        var shown = w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "the paid answer");
        var buttons = string.Join(" | ", w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string ?? AutomationProperties.GetName(b)));
        w.Close();
        Assert.True(shown, "not shown; buttons: " + buttons);
    });

    [Fact]
    public async Task A_late_answer_of_a_cleared_talk_leaves_the_new_question_alone()
    {
        var first = new TaskCompletionSource<string>(); var second = new TaskCompletionSource<string>();
        var n = 0;
        var vm = Vm();
        vm.AskQuestion = (_, _, _, _) => ++n == 1 ? first.Task : second.Task;
        Send(vm, "one");
        var old = vm.Turn!;
        await vm.OnPlayerChanged();
        Send(vm, "two");
        first.SetException(new CoachTakeException(TakeState.BadKey));
        Assert.True(SpinWait.SpinUntil(() => !old.Pending, 5000));
        Assert.Equal(("two", true, true), (vm.Turn!.Question, vm.Turn.Pending, vm.TalkOpen));
        Assert.False(vm.SendQuestionCommand.CanExecute(null));
        second.SetResult("ok");
        Assert.True(SpinWait.SpinUntil(() => vm.Turn!.Answered, 5000));
        Assert.Equal("ok", vm.Turn.Answer);
    }

    /// <summary>The new key is saved while the question still waits on the old one: its refusal must not send the player back to Settings for good.</summary>
    [Fact]
    public void A_refusal_of_the_old_key_after_a_new_one_was_saved_offers_try_again()
    {
        var wait = new TaskCompletionSource<string>();
        var vm = Vm();
        vm.AskQuestion = (_, _, _, _) => wait.Task;
        Send(vm, "q");
        vm.Settings = vm.Settings with { AiKeyProtected = "new" };
        wait.SetException(new CoachTakeException(TakeState.BadKey));
        Assert.True(SpinWait.SpinUntil(() => vm.Turn!.Problem, 5000));
        Assert.Equal("Try again", vm.Turn!.Action);
    }

    [Fact]
    public Task The_caret_stops_when_the_game_starts_with_the_field_in_focus() => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        Box(w).Focus(); w.KeyTextInput("abc"); Settle(w);
        var p = Box(w).GetVisualDescendants().OfType<TextPresenter>().Single();
        bool Blinks() => typeof(TextPresenter).GetField("_caretTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(p) is DispatcherTimer { IsEnabled: true };
        Assert.True(Blinks());
        vm.GameRunning = true; Settle(w);
        var still = !Blinks();
        w.KeyTextInput("d"); Settle(w);
        var stillAfterTyping = !Blinks();
        w.Close();
        Assert.Equal((true, true), (still, stillAfterTyping));
    }, CancellationToken.None);

    [Theory, InlineData(1), InlineData(2), InlineData(3)]
    public void Old_games_without_spacing_or_goals_and_a_session_of_one_make_a_prompt(int size)
    {
        var h = GameHistory.InMemory();
        for (var i = 0; i < 5; i++) { var at = Now.AddDays(-1).AddMinutes(-10 * i); h.Add(DashboardFixture.Game(at, true, teamSize: size), at.ToUniversalTime()); }
        var vm = new MainViewModel(WithKey) { History = h, Clock = () => Now };
        vm.Refresh();
        vm.Replays.Add(new ReplayEntry("20:00", "") { Game = h.AllGames()[0] });
        var data = Data(vm.Facts());
        Assert.Single(data["session"]!.AsArray());
        Assert.Equal(4, data["earlier_games"]!.AsArray().Count);
        Assert.Null(data["usual_win"]!["teammate_distance_cars"]); // unknown is not 0
        Assert.Equal(0, (int)data["usual_loss"]!["games"]!);
        Assert.Null(data["the_7_days_before"]);
        Assert.Null(data["session"]![0]!["goals_against"]); // 3-1: one goal, nothing known about it
    }

    /// <summary>A stat that no game of the week has must not be sent as 0.</summary>
    [Fact]
    public void Totals_do_not_turn_a_missing_stat_into_a_zero()
    {
        var g = Game(Now.AddHours(-1), true, "2-0");
        var me = new Dictionary<string, double>(g.Players[Name]);
        me.Remove("dc_behind");
        g = g with { Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { [Name] = me } };
        var h = GameHistory.InMemory();
        h.Add(g, Now.ToUniversalTime());
        var vm = new MainViewModel(WithKey) { History = h, Clock = () => Now };
        vm.Refresh();
        Assert.Null(Data(vm.Facts())["last_7_days"]!["in_wins"]!["dc_behind"]);
    }

    [Theory]
    [InlineData("You\u2019re 14\u20139 \u2014 not bad\u2026")]
    [InlineData("Non\u2011breaking hyphen, 55\u00a0%, 1\u202f000")]
    [InlineData("42% \u2192 55%, \u2248 5, \u2264 12, \u2212 3, 2\u00d7 \u2022 a")]
    [InlineData("**Bold** and `code`")]
    [InlineData("Größe, façade, señor, Ærø, Ğ ı ş, Đ")]
    [InlineData("Ви були останнім")]
    public Task Fonts_of_likely_ai_text(string text) => Still(() =>
    {
        var t = new TextBlock { [JohnText.TextProperty] = text, FontSize = 17 };
        var w = new Window { Content = t, Width = 960, Height = 200 };
        w.Show(); Settle(w);
        var runs = t.TextLayout.TextLines.SelectMany(l => l.TextRuns).OfType<ShapedTextRun>().ToList();
        var fonts = string.Join(",", runs.Select(r => r.GlyphRun.GlyphTypeface.FamilyName).Distinct());
        var missing = runs.Any(r => r.ShapedBuffer.Any(g => g.GlyphIndex == 0));
        w.Close();
        Assert.True(fonts is "Fredoka" or "Inter Medium" && !missing, $"{fonts}; missing {missing}");
    });

    /// <summary>Tab order and names of all that the ask part shows, and that the focus holds in the field and on the way to the dashboard and back.</summary>
    [Fact]
    public Task The_way_there_and_back_by_keyboard_keeps_the_focus() => Still(() =>
    {
        var vm = Shown();
        var w = Open(vm);
        Box(w).Focus(); w.KeyTextInput("q"); w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); w.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None); Settle(w);
        Assert.True(Box(w).IsFocused);
        void Names() => Assert.All(w.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b) ?? b.Content as string)));
        Names();
        var there = w.FindControl<Button>("Switch")!;
        for (var i = 0; i < 40 && w.FocusManager!.GetFocusedElement() != there; i++) { w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); Settle(w); }
        foreach (var open in new[] { true, false })
        {
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); w.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None); Settle(w);
            Assert.Equal(open, vm.DashboardOpen);
            Assert.Same(there, w.FocusManager!.GetFocusedElement());
            Names();
        }
        w.Close();
    });

    /// <summary>Avalonia on Windows raises one text event for each half of an emoji that comes in as key packets: the first half must wait for the second.</summary>
    [Fact]
    public Task An_emoji_that_comes_in_two_text_events_can_be_typed() => Still(() =>
    {
        var w = Open(Shown());
        Box(w).Focus();
        foreach (var part in new[] { "gg ", "\ud83d", "\ude00" }) { w.KeyTextInput(part); Settle(w); }
        var text = Box(w).Text;
        w.Close();
        Assert.Equal("gg \U0001F600", text);
    });

    /// <summary>A late answer or error shows at once, still while the game runs, and leaves the field alone.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public Task A_late_answer_or_error_leaves_the_field_alone_also_in_a_game(bool running, bool answers) => Still(() =>
    {
        var vm = Shown(running);
        var wait = new TaskCompletionSource<string>();
        vm.AskQuestion = (_, _, _, _) => wait.Task;
        var w = Open(vm, 720);
        Send(vm, "one"); Settle(w);
        Box(w).Focus(); w.KeyTextInput("next"); Settle(w);
        if (answers) wait.SetResult("late answer"); else wait.SetException(new CoachTakeException(TakeState.Timeout));
        Settle(w);
        var seen = w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == (answers ? "late answer" : "No answer from the AI in 20 seconds."));
        var state = (vm.TalkOpen, seen, Box(w).IsFocused, Box(w).Text, Box(w).CaretIndex, vm.Turn!.Moves);
        w.Close();
        Assert.Equal((true, true, true, "next", 4, false), state);
    });

    /// <summary>A stat that older games lack is not a 0 in "your usual loss" either: the Tonight card and his takes use it.</summary>
    [Fact]
    public void The_usual_of_a_game_leaves_a_missing_stat_out()
    {
        var past = Enumerable.Range(1, 6).Select(i => Game(Now.AddHours(-i), false, "0-2", dc: 6)).Select((g, i) => i >= 4 ? g : g with
        {
            Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { [Name] = g.Players[Name].Where(p => p.Key != "dc_behind").ToDictionary() },
        }).ToArray();
        Assert.Equal(2, Baseline.Compare(Game(Now, false, "0-2", dc: 6), past).Stats.Single(s => s.Key == "dc_behind").Usual);
    }
}
