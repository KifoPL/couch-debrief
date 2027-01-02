using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.AskFixture;

namespace CouchDebrief.Tests;

/// <summary>Time that stands still until a test moves it.</summary>
sealed class FakeTime : TimeProvider
{
    readonly List<Alarm> _alarms = [];
    readonly Lock _lock = new();
    long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _now;
    public override DateTimeOffset GetUtcNow() => new(_now, TimeSpan.Zero);

    public void Go(TimeSpan by, Action? each = null)
    {
        var end = _now + by.Ticks;
        while (true)
        {
            Alarm? next;
            lock (_lock) next = _alarms.Where(a => a.At <= end).MinBy(a => a.At);
            if (next is null) break;
            (_now, next.At) = (Math.Max(_now, next.At), long.MaxValue);
            next.Ring();
            each?.Invoke();
        }
        _now = end;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var alarm = new Alarm(this, () => callback(state));
        lock (_lock) _alarms.Add(alarm);
        alarm.Change(dueTime, period);
        return alarm;
    }

    sealed class Alarm(FakeTime time, Action ring) : ITimer
    {
        public long At = long.MaxValue;
        public void Ring() => ring();
        public bool Change(TimeSpan due, TimeSpan period) { At = due == Timeout.InfiniteTimeSpan ? long.MaxValue : time._now + due.Ticks; return true; }
        public void Dispose() { lock (time._lock) time._alarms.Remove(this); }
        public ValueTask DisposeAsync() { Dispose(); return default; }
    }
}

/// <summary>The coach's words while they come in (issue #125): what grows, how often, and what is left alone.</summary>
[Collection(HeadlessUi.Name)]
public class StreamTalkTests
{
    static Task Ui(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Settle(Window w) { for (var i = 0; i < 4; i++) { Pump(); w.UpdateLayout(); } }

    /// <summary>One reply on its way: the test sends its pieces and its end.</summary>
    internal sealed class Reply(Action<string> soFar, CancellationToken stop, IReadOnlyList<(string Question, string Answer)>? earlier = null)
    {
        readonly TaskCompletionSource<string> _end = new();
        public IReadOnlyList<(string Question, string Answer)>? Earlier => earlier;
        public Task<string> Task { get { stop.Register(() => _end.TrySetCanceled(stop)); return _end.Task; } }
        public void Says(string raw) { soFar(raw); Pump(); }
        /// <summary>As a source does it: on whatever thread this is.</summary>
        public void Raw(string raw) => soFar(raw);
        public void Ends(string text) { _end.TrySetResult(text); Pump(); }
        public void Fails(TakeState kind) { _end.TrySetException(new CoachTakeException(kind)); Pump(); }
    }

    internal sealed class Night
    {
        public readonly FakeTime Time = new();
        public readonly List<Reply> Takes = [], Sums = [], Answers = [];
        public readonly InMemoryDebriefStore Words = new();
        public DateTime Clock = Now;
        public readonly MainViewModel Vm;
        /// <summary>A replay is being read until this is done.</summary>
        public TaskCompletionSource Read = new();
        int _saved;

        public Night(bool running = true, Settings? settings = null, int older = 0, DateTime? start = null)
        {
            var history = GameHistory.InMemory();
            for (var i = older; i > 0; i--)
            {
                var g = DashboardFixture.Game(Now.AddHours(-12 * i), i % 2 == 0);
                history.Add(g, Now.AddHours(-12 * i));
                if (i <= 30) Words.Save(new GameDebrief(g.File, Now.AddHours(-12 * i), g.Result, $"Take {i}."));
            }
            Read.SetResult();
            static T Add<T>(List<T> list, T item) { list.Add(item); return item; }
            Vm = new MainViewModel(settings ?? WithKey)
            {
                Time = Time, Clock = () => Clock, GameStartedAt = start is null ? DashboardFixture.Started(Now.AddMinutes(-40)) : () => start, History = history, HistoryRead = true, Debriefs = Words, GameRunning = true,
                Analyze = async (path, _) => { await Read.Task; return Game(Now.AddMinutes(int.Parse(path)), true, "2-1"); },
                AskCoach = (_, f, ct) => Add(Takes, new(f, ct)).Task, AskSession = (_, f, ct) => Add(Sums, new(f, ct)).Task,
                AskQuestion = (_, earlier, f, ct) => Add(Answers, new(f, ct, earlier)).Task,
            };
            Vm.Refresh();
            Save();
            if (running) return;
            Takes[0].Ends("Call it."); // or the summary waits
            Close();
        }

        public Reply Save()
        {
            var asked = Takes.Count;
            _ = Vm.OnReplaySaved($"{(Clock > Now ? (int)(Clock - Now).TotalMinutes : -30 + 7 * _saved++)}"); // a match that just ended
            for (var i = 0; i < 2000 && Takes.Count == asked; i++) { Pump(); Thread.Sleep(1); }
            return Takes[^1];
        }
        public Reply Close() { Vm.GameRunning = false; Pump(); return Sums[^1]; }
        public Reply Ask(string question = "Why?") { Vm.Question = question; Vm.SendQuestionCommand.Execute(null); Pump(); return Answers[^1]; }
        public void Go(double seconds) { Time.Go(TimeSpan.FromSeconds(seconds), Pump); Pump(); }
        public T Bubble<T>() where T : TalkItem => Vm.Talk.OfType<T>().Last();
        public TalkAnswer Answer => Bubble<TalkAnswer>();
    }

    static (string Text, string Note, bool Ready, TalkStage Stage) Look(TalkItem t) => (t.Text, t.Note, t.Ready, t.Stage);

    // ---- The bubble ----

    [Fact]
    public Task An_answer_takes_the_place_of_the_waiting_line_and_grows_in_the_same_bubble() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        var (bubble, pose, state) = (n.Answer, n.Vm.HeroPose, n.Vm.JohnState);
        Assert.Equal(("", "John is going over your games…", false, TalkStage.Dots), Look(bubble));
        ai.Says("You");
        Assert.Equal(("", "John is going over your games…", false, TalkStage.Dots), Look(bubble)); // no whole word yet
        n.Go(0.1); ai.Says("You were last");
        Assert.Equal(("You were", "", false, TalkStage.Dots), Look(bubble));
        n.Go(0.1); ai.Says("You were last back, ");
        Assert.Equal("You were last back", bubble.Text);
        Assert.Equal((pose, state, true), (n.Vm.HeroPose, n.Vm.JohnState, n.Vm.Turn!.Pending));
        ai.Ends("You were last back, twice.");
        Assert.Same(bubble, n.Answer);
        Assert.Equal(("You were last back, twice.", "", true, TalkStage.None), Look(bubble));
        Assert.Null(bubble.Spoken);
    });

    [Fact]
    public Task A_take_and_a_summary_grow_while_the_game_is_closed_and_their_links_come_with_the_whole_text() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Save();
        var take = n.Bubble<TalkTake>();
        var label = take.Label;
        ai.Says("Call it before");
        Assert.Equal(("Call it", ""), (take.Text, take.Note));
        Assert.Equal((false, false, label, "", false), (take.CanShare, take.LinksBelow, take.Label, take.Entry.Take, take.Entry.HasTake));
        ai.Ends("Call it before you go.");
        Assert.Equal((true, "Call it before you go."), (take.CanShare, take.Text));

        n.Sums[0].Says("One win, no");
        var sum = n.Bubble<TalkSummary>();
        var record = sum.Record;
        Assert.Equal(("One win", false, false, ""), (sum.Text, sum.Ready, sum.CanShare, n.Vm.SummaryTake));
        n.Sums[0].Ends("One win, no losses.");
        Assert.Same(sum, n.Bubble<TalkSummary>());
        Assert.Equal(("One win, no losses.", true, record), (sum.Text, sum.Ready, sum.Record));
        Assert.Equal("One win, no losses.", Assert.Single(n.Words.Sessions()).Summary);
    });

    [Fact]
    public Task Another_name_for_the_coach_leaves_the_words_so_far() => Ui(() =>
    {
        var n = new Night(running: false);
        n.Ask().Says("You were last");
        n.Vm.Settings = n.Vm.Settings with { Coach = CoachId.Vanessa };
        Pump();
        Assert.Equal(("You were", "", false, TalkStage.Dots), Look(n.Answer));
        Assert.Equal($"{n.Vm.Settings.CoachFirst} is going over your games…", n.Answer.Spoken);
        Assert.NotEqual("John", n.Vm.Settings.CoachFirst);
    });

    [Fact]
    public Task A_source_that_starts_again_starts_the_text_again() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        ai.Says("One two three ");
        n.Go(0.1); ai.Says("Uno d");
        Assert.Equal("Uno", n.Answer.Text);
        n.Go(0.1); ai.Says("U");
        Assert.Equal(("", "John is going over your games…"), (n.Answer.Text, n.Answer.Note));
    });

    // ---- How often ----

    [Theory, InlineData(false, 12), InlineData(true, 5)]
    public Task Updates_are_grouped(bool running, int most) => Ui(() =>
    {
        var n = new Night(running);
        var ai = n.Ask();
        List<long> at = [];
        n.Answer.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TalkItem.Text)) at.Add(n.Time.GetTimestamp()); };
        var text = "";
        for (var i = 0; i < 250; i++) { ai.Says(text += "a "); n.Go(0.01); } // 100 pieces a second
        Assert.InRange(at.Count, most * 2.5 - 2, most * 2.5 + 1);
        Assert.All(at, t => Assert.InRange(at.Count(u => u >= t && u < t + TimeSpan.TicksPerSecond), 0, most));
        n.Go(1);
        Assert.Equal(CoachPrompt.SoFar(text, CoachPrompt.MaxAnswer), n.Answer.Text); // the last group is not lost
    });

    [Fact]
    public Task A_moving_answer_is_not_cut_and_a_silent_one_is() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        n.Go(19); Assert.True(n.Vm.Turn!.Pending);
        ai.Says("One ");
        for (var i = 0; i < 4; i++) { n.Go(19); Assert.True(n.Vm.Turn!.Pending); ai.Says($"One {i} "); }
        n.Go(19.9); Assert.True(n.Vm.Turn!.Pending);
        n.Go(0.2);
        Assert.Equal(TakeState.Timeout, n.Vm.Turn!.State);
        Assert.Equal(("One 3", "The rest of the answer never came.", "Try again"), (n.Answer.Text, n.Answer.Note, n.Answer.Action));
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task Two_minutes_are_the_end_for_any_reply(bool shown) => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        for (var i = 1; i < 120; i++) { n.Go(1); ai.Says(shown ? "word " : "word"); Assert.True(n.Vm.Turn!.Pending); }
        n.Go(1.1);
        Assert.Equal((TakeState.TooLong, shown ? "The rest of the answer never came." : "No answer from the AI in 2 minutes.", "Try again"), (n.Vm.Turn!.State, n.Answer.Note, n.Answer.Action));
        n.Vm.RunTalkActionCommand.Execute(n.Answer); Pump();
        Assert.Equal((2, "John is going over your games…"), (n.Answers.Count, n.Answer.Note));
    });

    public static TheoryData<TakeState, bool, string> Lines
    {
        get
        {
            var all = new TheoryData<TakeState, bool, string>();
            foreach (var kind in new[] { TakeState.Failed, TakeState.Timeout, TakeState.TooLong }) all.Add(kind, true, "The rest of the answer never came.");
            all.Add(TakeState.Failed, false, "Couldn't reach the AI.");
            all.Add(TakeState.Timeout, false, "No answer from the AI in 20 seconds.");
            all.Add(TakeState.TooLong, false, "No answer from the AI in 2 minutes.");
            foreach (var shown in new[] { true, false })
            {
                all.Add(TakeState.BadKey, shown, "The AI endpoint turned your key down.");
                all.Add(TakeState.UsedUp, shown, "Your Copilot allowance is used up until the 1st.");
                all.Add(TakeState.RateLimited, shown, "The AI says too many requests.");
            }
            return all;
        }
    }

    [Theory, MemberData(nameof(Lines))]
    public Task The_line_says_if_a_part_or_all_of_it_is_missing(TakeState kind, bool shown, string line) => Ui(() =>
    {
        var n = new Night(running: false);
        var (take, sum) = (n.Save(), n.Sums[0]);
        var answer = n.Ask();
        foreach (var ai in new[] { answer, take, sum }) { if (shown) ai.Says("One two"); ai.Fails(kind); }
        Assert.Equal((shown ? "One" : "", line), (n.Answer.Text, n.Answer.Note));
        Assert.Equal((shown ? "One" : "", line), (n.Bubble<TalkSummary>().Text, n.Bubble<TalkSummary>().Note));
        if (kind != TakeState.RateLimited) Assert.Equal((shown ? "One" : "", line), (n.Bubble<TalkTake>().Text, n.Bubble<TalkTake>().Note)); // that one counts down
    });

    // ---- While Rocket League runs ----

    [Fact]
    public Task While_the_game_runs_a_take_and_an_answer_grow() => Ui(() =>
    {
        var n = new Night();
        n.Takes[0].Says("Call it before");
        var take = n.Bubble<TalkTake>();
        Assert.Equal(("Call it", "", false, TalkStage.Dots), Look(take));
        n.Go(15); n.Takes[0].Says("Call it before you go"); n.Go(15); // its pieces count against the silence
        Assert.Equal("Call it before you", take.Text);
        n.Takes[0].Ends("Call it before you go.");
        Assert.Equal("Call it before you go.", take.Text);

        n.Ask().Says("You were last");
        Assert.Equal(("You were", "", false, TalkStage.Dots), Look(n.Answer));
        Assert.Equal(TimeSpan.Zero, n.Vm.CaretBlink);
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task An_answer_on_screen_goes_on_when_the_game_starts(bool fails) => Ui(() =>
    {
        var n = new Night(running: false);
        n.Ask("First?").Ends("Yes.");
        var ai = n.Ask();
        ai.Says("You were last");
        var bubble = n.Answer;
        n.Clock = Now.AddMinutes(1);
        n.Vm.GameRunning = true; Pump();
        Assert.Same(bubble, n.Vm.Talk[^1]); // nothing comes under it: his usual line is above the question
        Assert.IsType<TalkQuestion>(n.Vm.Talk[^2]);
        Assert.IsType<TalkNow>(n.Vm.Talk[^3]);
        Assert.Equal(("You were", "", false, TalkStage.Dots), Look(bubble));
        Assert.Same(n.Vm.Turn, Assert.Single(n.Vm.Turns));
        n.Go(0.5); ai.Says("You were last back ");
        Assert.Equal("You were last back", bubble.Text);
        if (fails)
        {
            ai.Fails(TakeState.Failed);
            Assert.Equal(("You were last back", "The rest of the answer never came.", "Try again"), (bubble.Text, bubble.Note, bubble.Action));
            n.Vm.RunTalkActionCommand.Execute(bubble); Pump();
            Assert.Equal(3, n.Answers.Count);
            ai = n.Answers[^1];
        }
        ai.Ends("You were last back.");
        Assert.Contains(bubble, n.Vm.Talk);
        n.Clock = Now.AddHours(1); n.Vm.Refresh(); Pump();
        Assert.Same(bubble, n.Vm.Talk[^1]); // complete, and an hour later: nothing changed places
        Assert.IsType<TalkQuestion>(n.Vm.Talk[^2]);
        Assert.IsType<TalkNow>(n.Vm.Talk[^3]);
        n.Ask("And now?"); // something new
        Assert.Equal("And now?", Assert.IsType<TalkQuestion>(n.Vm.Talk[^2]).Text);
        Assert.Empty(n.Vm.Talk.OfType<TalkNow>());
        Assert.Equal(["Yes.", "You were last back."], n.Words.Questions().Select(q => q.Answer));
    });

    [Fact]
    public Task An_answer_without_a_word_yet_goes_when_the_game_starts() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        n.Vm.GameRunning = true; Pump();
        ai.Says("You were last"); ai.Ends("You were last back.");
        Assert.Empty(n.Vm.Talk.OfType<TalkAnswer>());
        Assert.Empty(n.Words.Questions());
    });

    [Fact]
    public Task A_take_on_screen_goes_on_when_the_game_starts() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Save();
        ai.Says("Call it before");
        var take = n.Bubble<TalkTake>();
        n.Vm.GameRunning = true; Pump();
        n.Go(1); ai.Says("Call it before you go"); n.Go(1);
        Assert.Equal(("Call it before you", "", false, TalkStage.Dots), Look(take));
        ai.Ends("Call it before you go.");
        Assert.Contains(take, n.Vm.Talk);
        Assert.Equal(("Call it before you go.", "", true, TalkStage.None), Look(take));
    });

    [Theory, InlineData(false), InlineData(true)]
    public Task A_summary_on_screen_goes_on_when_the_game_starts_and_is_kept_when_it_is_whole(bool fails) => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Sums[0];
        ai.Says("One win, no");
        var sum = n.Bubble<TalkSummary>();
        var (when, record) = (sum.When, sum.Record);
        n.Clock = Now.AddMinutes(1);
        n.Vm.GameRunning = true; Pump();
        n.Go(1); ai.Says("One win, no losses, good"); n.Go(1);
        Assert.Contains(sum, n.Vm.Talk);
        Assert.Equal(("One win, no losses", "", false, TalkStage.Dots), Look(sum));
        Assert.Equal((when, record, false, false), (sum.When, sum.Record, n.Vm.HasSummary, sum.CanShare));
        if (fails)
        {
            ai.Fails(TakeState.RateLimited);
            Assert.Equal(("One win, no losses", "The AI says too many requests.", "Try now"), (sum.Text, sum.Note, sum.Action));
            Assert.Null(Assert.Single(n.Words.Sessions()).Summary);
            n.Vm.RunTalkActionCommand.Execute(sum); Pump();
            Assert.Equal(("", "John is going over tonight…"), (sum.Text, sum.Note));
            ai = n.Sums[1];
        }
        ai.Ends("One win, no losses.");
        Assert.Contains(sum, n.Vm.Talk);
        Assert.Equal(("One win, no losses.", "", true, TalkStage.None), Look(sum));
        Assert.Equal("One win, no losses.", Assert.Single(n.Words.Sessions()).Summary);
        Assert.Equal(TakeState.None, n.Vm.SummaryState); // the running session has none

        // The next session's summary is one of its own.
        n.Clock = Now.AddMinutes(12);
        n.Save().Ends("Good.");
        Assert.DoesNotContain(sum, n.Vm.Talk); // the first thing said in this one folds the last one
        n.Clock = Now.AddMinutes(20);
        n.Close().Ends("Another win.");
        n.Vm.OpenPiles();
        Assert.Equal(["One win, no losses.", "Another win."], n.Vm.Talk.OfType<TalkSummary>().Select(s => s.Text));
    });

    [Fact]
    public Task A_new_key_asks_again_for_a_summary_of_the_session_before() => Ui(() =>
    {
        var n = new Night(running: false);
        n.Sums[0].Says("One win, no");
        n.Vm.GameRunning = true; Pump();
        n.Sums[0].Fails(TakeState.BadKey);
        Assert.Equal("One win", n.Bubble<TalkSummary>().Text);
        n.Vm.Settings = n.Vm.Settings with { AiKeyProtected = "new" }; Pump();
        n.Sums[1].Ends("One win, no losses.");
        Assert.Equal("One win, no losses.", Assert.Single(n.Words.Sessions()).Summary);
    });

    // ---- What went wrong ----

    [Fact]
    public Task A_broken_off_answer_stays_above_its_error_and_goes_nowhere_else() => Ui(() =>
    {
        var n = new Night(running: false);
        n.Ask("First?").Ends("Yes.");
        var ai = n.Ask();
        ai.Says("You were last");
        ai.Fails(TakeState.Failed);
        Assert.Equal(("You were", "The rest of the answer never came.", "Try again", false), (n.Answer.Text, n.Answer.Note, n.Answer.Action, n.Answer.Ready));
        Assert.Equal("", n.Vm.Turn!.Answer);
        n.Vm.DashboardOpen = true; n.Vm.DashboardOpen = false; // built again: the words are still there
        Assert.Equal("You were", n.Answer.Text);
        Assert.Equal("Yes.", Assert.Single(n.Words.Questions()).Answer);

        n.Vm.RunTalkActionCommand.Execute(n.Answer); Pump();
        Assert.Equal(("", "John is going over your games…"), (n.Answer.Text, n.Answer.Note));
        Assert.Equal([("First?", "Yes.")], n.Answers[^1].Earlier!);
        n.Answers[^1].Fails(TakeState.Failed);
        n.Ask("Other?");
        Assert.Equal([("First?", "Yes.")], n.Answers[^1].Earlier!);
    });

    [Fact]
    public Task A_broken_off_take_is_not_kept_or_shared() => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Save();
        ai.Says("Call it before");
        ai.Fails(TakeState.Failed);
        var take = n.Bubble<TalkTake>();
        Assert.Equal(("Call it", "The rest of the answer never came.", "Try again", false, false), (take.Text, take.Note, take.Action, take.CanShare, take.LinksBelow));
        Assert.Null(n.Vm.HeroShare);
        Assert.Single(n.Words.Games()); // the first game's
        n.Vm.RunTalkActionCommand.Execute(take); Pump();
        Assert.Equal("", take.Text);
        n.Takes[^1].Ends("Call it early.");
        Assert.Equal("Call it early.", take.Text);
    });

    [Fact]
    public Task A_late_piece_changes_nothing() => Ui(() =>
    {
        var n = new Night(running: false);
        var first = n.Ask("First?");
        first.Says("One two "); first.Ends("One two three.");
        void Late(Reply ai) { ai.Says("Late late late "); n.Go(1); ai.Says("Late late late late "); n.Go(1); }
        Late(first);
        Assert.Equal(("One two three.", "", true, TalkStage.None), Look(n.Answer));

        var second = n.Ask("Second?");
        Late(first);
        Assert.Equal(["One two three.", ""], n.Vm.Talk.OfType<TalkAnswer>().Select(a => a.Text));
        second.Says("Four five "); second.Fails(TakeState.Failed);
        Late(second);
        Assert.Equal(("Four five", "The rest of the answer never came."), (n.Answer.Text, n.Answer.Note));

        var third = n.Ask("Third?");
        third.Says("Six seven ");
        _ = n.Vm.OnPlayerChanged(); Pump();
        Late(third); Late(n.Sums[0]);
        third.Ends("Six seven eight."); n.Sums[0].Ends("One win.");
        Assert.DoesNotContain(n.Vm.Talk, t => t.Text.StartsWith("Late") || t.Text.StartsWith("Six") || t.Text == "One win.");
        Assert.Single(n.Words.Questions());
    });

    [Fact]
    public Task Shutting_down_in_the_middle_changes_nothing() => Ui(() =>
    {
        var n = new Night(running: false);
        using var app = new CancellationTokenSource();
        var entry = n.Vm.Replays[0];
        var asking = n.Vm.AskTake(entry, app.Token);
        n.Takes[^1].Says("Call it before");
        var before = Look(n.Bubble<TalkTake>());
        app.Cancel(); Pump();
        n.Takes[^1].Says("Call it before you go "); n.Go(1);
        Assert.True(asking.IsCanceled);
        Assert.Equal(before, Look(n.Bubble<TalkTake>()));
    });

    /// <summary>One process, so the same start: its game was missed for a moment while the summary grew.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task The_same_session_twice_has_one_summary(bool fails) => Ui(() =>
    {
        var n = new Night(running: false, start: Now.AddMinutes(-40));
        n.Sums[0].Says("One win, no");
        n.Vm.GameRunning = true; Pump();
        if (fails) n.Sums[0].Fails(TakeState.Failed);
        n.Close();
        n.Vm.Refresh(); Pump();
        Assert.Single(n.Vm.Talk.OfType<TalkSummary>());
        if (!fails) n.Sums[0].Ends("One win, no losses.");
        n.Sums[1].Ends("One win.");
        n.Vm.Refresh(); Pump();
        Assert.Equal("One win.", Assert.Single(n.Vm.Talk.OfType<TalkSummary>()).Text);
    });

    /// <summary>The replacing summary stands where its session ended, not where the old one did, and what still comes of the old one is not shown or kept.</summary>
    [Fact]
    public Task The_new_summary_of_a_session_comes_after_its_new_games() => Ui(() =>
    {
        var n = new Night(running: false, start: Now.AddMinutes(-40));
        n.Sums[0].Says("One win, no");
        n.Vm.GameRunning = true; Pump();
        n.Clock = Now.AddMinutes(5);
        n.Save().Ends("Another.");
        n.Clock = Now.AddMinutes(10);
        n.Close();
        n.Sums[0].Says("One win, no losses so"); n.Go(1); n.Sums[0].Ends("One win, no losses.");
        var summary = Assert.IsType<TalkSummary>(n.Vm.Talk[^1]);
        Assert.Equal(("", false), (summary.Text, summary.Ready));
        Assert.All(n.Words.Sessions(), s => Assert.Null(s.Summary));
        n.Sums[1].Ends("Two wins.");
        Assert.Equal("Two wins.", Assert.Single(n.Vm.Talk.OfType<TalkSummary>()).Text);
        Assert.Equal("Two wins.", Assert.Single(n.Words.Sessions()).Summary);
    });

    /// <summary>The first summary in every state when the same session closes again, and again: one bubble, one on file, and the last one counts.</summary>
    [Theory, InlineData("pending"), InlineData("growing"), InlineData("complete"), InlineData("failed"), InlineData("late failed"), InlineData("late complete")]
    public Task A_session_that_closes_three_times_has_one_summary(string first) => Ui(() =>
    {
        var n = new Night(running: false, start: Now.AddMinutes(-40));
        void One()
        {
            n.Vm.Refresh(); Pump();
            Assert.Equal(n.Vm.Talk.Count, n.Vm.Talk.Select(t => t.Key).Distinct().Count());
            Assert.InRange(n.Vm.Talk.OfType<TalkSummary>().Count(), 0, 1);
            Assert.Single(n.Words.Sessions());
        }
        for (var i = 0; i < 2; i++)
        {
            var ai = n.Sums[^1];
            if (first != "pending") ai.Says($"Old {i} and");
            if (first == "complete") ai.Ends($"Old {i}.");
            if (first == "failed") ai.Fails(TakeState.Failed);
            One();
            n.Clock = n.Clock.AddMinutes(2);
            n.Vm.GameRunning = true; Pump(); One();
            if (first == "late failed") ai.Fails(TakeState.Failed);
            if (first == "late complete") ai.Ends($"Old {i}.");
            One();
            n.Clock = n.Clock.AddMinutes(i == 0 ? 1 : -30); // the second time the PC clock was set back
            n.Close(); One();
            ai.Says($"Old {i} and more words"); n.Go(1); ai.Ends($"Old {i}."); One();
            Assert.Equal(("", false), (n.Bubble<TalkSummary>().Text, n.Bubble<TalkSummary>().Ready));
            Assert.Null(n.Words.Sessions()[0].Summary);
        }
        n.Sums[^1].Ends("New."); One();
        Assert.Equal(("New.", "New."), (n.Bubble<TalkSummary>().Text, n.Words.Sessions()[0].Summary));
    });

    /// <summary>An answer carried into a game, and what comes after it: a take, the end of the game, its summary, the next game.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task A_carried_answer_makes_room_for_what_comes_next(bool saves) => Ui(() =>
    {
        var n = new Night(running: false);
        n.Sums[0].Ends("One win.");
        n.Clock = Now.AddMinutes(1);
        var ai = n.Ask();
        ai.Says("You were last");
        n.Clock = Now.AddMinutes(2);
        n.Vm.GameRunning = true; Pump();
        var answer = n.Answer;
        ai.Ends("You were last back.");
        Assert.Same(answer, n.Vm.Talk[^1]);
        n.Clock = Now.AddMinutes(12);
        if (saves)
        {
            n.Save();
            Assert.IsType<TalkTake>(n.Vm.Talk[^1]);
            n.Takes[^1].Ends("Another.");
            Assert.Equal("Another.", n.Vm.Talk[^1].Text);
        }
        var asked = n.Sums.Count;
        n.Vm.GameRunning = false; Pump();
        Assert.Equal(asked + (saves ? 1 : 0), n.Sums.Count);
        if (saves) { n.Sums[^1].Ends("Two wins."); Assert.Equal("Two wins.", n.Vm.Talk[^1].Text); }
        n.Vm.OpenPiles(); // what was said before the saved game is in the last session's pile
        Assert.Contains(answer, n.Vm.Talk);
        Assert.Contains(n.Vm.Talk, t => t.Text == "One win.");
        n.Clock = Now.AddMinutes(13);
        n.Vm.GameRunning = true; Pump();
        Assert.IsType<TalkNow>(n.Vm.Talk[^1]); // nothing is coming in: his line is the newest
        n.Vm.OpenPiles();
        Assert.Contains(answer, n.Vm.Talk);
        Assert.Equal(("You were last back.", true), (answer.Text, answer.Ready));
        Assert.All(n.Vm.Talk.Where(t => t is not (TalkDay or TalkSession or TalkOlder)), t => Assert.NotEqual("", t.Text));
    });

    /// <summary>A clock that was set back: things from tomorrow, then his line of today. Each day still has one line.</summary>
    [Fact]
    public Task A_clock_set_back_does_not_repeat_a_day() => Ui(() =>
    {
        var n = new Night(older: 3);
        n.Takes[0].Ends("Call it.");
        n.Clock = Now.AddDays(1); n.Save().Ends("Call it off.");
        n.Clock = Now; n.Vm.GameRunning = false; n.Vm.GameRunning = true; Pump();
        Assert.Equal(n.Vm.Talk.Count, n.Vm.Talk.Select(t => t.Key).Distinct().Count());
        Assert.IsType<TalkNow>(n.Vm.Talk[^1]);
    });

    /// <summary>Copilot's files went and came back after the first words: asked again at once, with the state pending all the time.</summary>
    [Fact]
    public Task Words_go_at_once_when_it_is_asked_again_while_pending() => Ui(() =>
    {
        var n = new Night();
        n.Vm.GameRunning = false; Pump(); // its take first, then the summary
        n.Takes[0].Says("Call it before");
        var take = n.Bubble<TalkTake>();
        Assert.Equal("Call it", take.Text);
        n.Takes[0].Fails(TakeState.NoRuntime);
        Assert.Equal(2, n.Takes.Count);
        Assert.Equal(("", "John is watching the replay…", false, TalkStage.None), Look(take)); // the summary under it has the dots
        n.Takes[1].Ends("Call it.");

        n.Sums[0].Says("One win, no");
        var summary = n.Bubble<TalkSummary>();
        Assert.Equal("One win", summary.Text);
        n.Sums[0].Fails(TakeState.NoRuntime);
        Assert.Equal(2, n.Sums.Count);
        Assert.Equal("", summary.Text);
        Assert.Null(summary.Spoken);
        Assert.NotEqual("", summary.Note);
    });

    [Fact]
    public Task A_take_and_an_answer_that_come_together_stay_apart() => Ui(() =>
    {
        var n = new Night(running: false);
        var (answer, take) = (n.Ask(), n.Save());
        for (var i = 1; i < 6; i++)
        {
            var (a, t) = (string.Concat(Enumerable.Repeat("answer ", i)), string.Concat(Enumerable.Repeat("take ", i)));
            Task.WaitAll(Task.Run(() => { foreach (var c in new[] { a[..^4], a }) answer.Raw(c); }), Task.Run(() => { foreach (var c in new[] { t[..^3], t }) take.Raw(c); }));
            n.Go(0.2);
            Assert.Equal((a.Trim(), t.Trim()), (n.Answer.Text, n.Bubble<TalkTake>().Text));
        }
        take.Ends("Take."); answer.Ends("Answer.");
        Assert.Equal(("Answer.", "Take."), (n.Answer.Text, n.Bubble<TalkTake>().Text));
    });

    // ---- What it costs ----

    /// <summary>With 1000 older games: a piece is one bubble's text. The conversation is not built, no history is read, nothing is saved.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task A_piece_costs_one_bubble(bool running) => Ui(() =>
    {
        var n = new Night(running, older: 1000);
        if (running) n.Takes[0].Ends("Call it."); else n.Sums[0].Ends("One win.");
        var ai = n.Ask();
        List<string?> changes = [];
        void Heard(object? s, PropertyChangedEventArgs e) => changes.Add($"{s!.GetType().Name}.{e.PropertyName}");
        n.Vm.PropertyChanged += Heard; n.Vm.Turn!.PropertyChanged += Heard;
        foreach (var t in n.Vm.Talk) t.PropertyChanged += Heard;
        foreach (var r in n.Vm.Replays) r.PropertyChanged += Heard;
        n.Vm.Talk.CollectionChanged += (_, _) => changes.Add("Talk");
        var (reads, saved) = (n.Vm.History.Reads, n.Words.Questions().Count);
        ai.Says("One ");
        changes.Clear();
        var text = "One ";
        for (var i = 0; i < 50; i++) { ai.Says(text += "word "); n.Go(0.5); }
        Assert.Equal((reads, saved), (n.Vm.History.Reads, n.Words.Questions().Count));
        Assert.Equal(50, changes.Count(c => c == "TalkAnswer.Text"));
        Assert.Equal(["TalkAnswer.HasText", "TalkAnswer.Text"], changes.Distinct().Order());
    });

    // ---- The window ----

    static MainWindow Open(MainViewModel vm, double height = 680)
    {
        var w = new MainWindow { DataContext = vm, Width = 960, Height = height };
        w.Show(); w.Activate(); Settle(w);
        return w;
    }
    static T In<T>(Window w, string name) where T : Control => w.FindControl<TalkView>("TalkPane")!.FindControl<T>(name)!;
    static string Long(int words) => string.Concat(Enumerable.Repeat("double commit ", words));

    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public Task The_newest_line_stays_in_sight_and_a_reading_place_holds(bool atEnd, bool running) => ScreenshotTests.Session.Dispatch(() =>
    {
        // With motion on: a growing bubble must not push. Its words come in by the frames that are run here.
        using var frames = new Frames();
        var n = new Night(running, older: 40);
        if (running) n.Takes[0].Ends("Call it.");
        n.Vm.OpenPiles(); // more than one screen
        var ai = n.Ask();
        var w = Open(n.Vm);
        var thread = In<ScrollViewer>(w, "Thread");
        var slide = (TranslateTransform)In<StackPanel>(w, "Lines").RenderTransform!;
        double End() => thread.Extent.Height - thread.Viewport.Height;
        ai.Says("One two "); Settle(w); frames.Run(w, 1500);
        thread.Offset = new(0, atEnd ? End() : End() - 200); Settle(w);
        var place = thread.Offset.Y;
        slide.Transitions = null; slide.Y = 0;
        for (var i = 1; i < 20; i++)
        {
            n.Go(0.5); ai.Says(Long(i)); frames.Run(w, 300);
            Assert.Equal((0d, null), (slide.Y, slide.Transitions));
            if (atEnd) Assert.InRange(End() - thread.Offset.Y, -1, 1); else Assert.Equal(place, thread.Offset.Y);
        }
        Assert.True(End() > place + 60, "the bubble grew");
        w.Close();
    }, CancellationToken.None);

    [Theory, InlineData(true), InlineData(false)]
    public Task Focus_the_typed_text_and_the_window_stay_as_they_are(bool running) => Ui(() =>
    {
        var n = new Night(running);
        n.Takes[0].Ends("Call it.");
        var ai = n.Ask();
        var w = Open(n.Vm);
        var other = new Window { Width = 200, Height = 200 };
        var box = w.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "Box");
        box.Focus(); w.KeyTextInput("Where was"); box.CaretIndex = 3; Settle(w);
        other.Show(); other.Activate(); Settle(w);
        var activated = 0;
        w.Activated += (_, _) => activated++;
        var before = (w.FocusManager!.GetFocusedElement(), box.Text, box.CaretIndex, w.IsActive, 0);
        for (var i = 1; i < 8; i++) { ai.Says(Long(i)); n.Go(0.5); Settle(w); Assert.Equal(before, (w.FocusManager!.GetFocusedElement(), box.Text, box.CaretIndex, w.IsActive, activated)); }
        ai.Ends("Done."); Settle(w);
        Assert.Equal(before, (w.FocusManager!.GetFocusedElement(), box.Text, box.CaretIndex, w.IsActive, activated));
        other.Close(); w.Close();
    });

    [Theory, InlineData("You were last back."), InlineData("You were last"), InlineData("Zażółć gęślą jaźń."), InlineData(null)]
    public Task A_screen_reader_gets_the_words_once(string? end) => Ui(() =>
    {
        var n = new Night(running: false);
        var ai = n.Ask();
        var w = Open(n.Vm);
        var words = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("words") && t.DataContext is TalkAnswer);
        var peer = ControlAutomationPeer.CreatePeerForElement(words);
        List<(string Name, AutomationLiveSetting Live)> told = [];
        peer.PropertyChanged += (_, e) => { if (e.Property == AutomationElementIdentifiers.NameProperty) told.Add((peer.GetName(), peer.GetLiveSetting())); };
        ai.Says("You were l"); Settle(w);
        Assert.Equal((true, 1d, "You were"), (words.IsEffectivelyVisible, words.Opacity, words.Text));
        Assert.Equal((AutomationLiveSetting.Off, "John is going over your games…"), (peer.GetLiveSetting(), peer.GetName()));
        told.Clear();
        n.Go(0.1); ai.Says("You were last "); Settle(w);
        Assert.Equal("You were last", words.Text);
        Assert.Empty(told);
        if (end is not null) ai.Ends(end); else ai.Fails(TakeState.Failed);
        Settle(w);
        // Broken off, the words can be found, and only the error line speaks up.
        Assert.Equal([(end ?? "You were last", end is null ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite)], told);
        w.Close();
    });

    /// <summary>Wherever the coach's font draws letter and mark apart, a screen reader gets whole letters.</summary>
    [Fact]
    public Task Names_and_words_are_read_as_whole_letters_everywhere() => Ui(() =>
    {
        const string name = "Śledź Żółw";
        var n = new Night(running: false);
        n.Sums[0].Ends(name);
        var w = Open(n.Vm);
        var settings = new SettingsWindow { DataContext = new SettingsViewModel(new Settings { CoachFirstName = name }) { Section = SettingsSection.Coach } };
        settings.Show(); Settle(settings);
        foreach (var root in new Window[] { w, settings })
        {
            var drawn = root.GetVisualDescendants().OfType<TextBlock>().Where(t => JohnText.GetText(t) is { Length: > 0 }).ToList();
            Assert.Contains(drawn, t => JohnText.GetText(t) == name);
            Assert.All(drawn, t =>
            {
                Assert.IsType<JohnWords>(t);
                var peer = ControlAutomationPeer.CreatePeerForElement(t);
                Assert.Equal((JohnText.GetText(t), AutomationControlType.Text, true), (peer.GetName(), peer.GetAutomationControlType(), peer.IsControlElement()));
            });
        }
        settings.Close(); w.Close();
        var strip = new GoalStrip();
        var verdict = Assert.Single(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(strip).OfType<JohnWords>());
        JohnText.SetText(verdict, name);
        Assert.Equal((name, AutomationLiveSetting.Polite), (ControlAutomationPeer.CreatePeerForElement(verdict).GetName(), ControlAutomationPeer.CreatePeerForElement(verdict).GetLiveSetting()));
    });

    /// <summary>The five stages of an answer in the window; the complete one is what the same answer looks like when it comes whole.</summary>
    [Fact]
    public Task The_stages_of_an_answer_render() => Ui(() =>
    {
        var vm = Vm(pump: Pump);
        Reply? ai = null;
        vm.AskQuestion = (_, _, f, ct) => (ai = new(f, ct)).Task;
        var w = Open(vm);
        vm.Question = GoalsAgainst; vm.SendQuestionCommand.Execute(null); Settle(w);
        var bubble = vm.Talk.OfType<TalkAnswer>().Single();
        void Shows(string raw) { ai!.Says(raw); for (var i = 0; i < 2000 && bubble.Text != CoachPrompt.SoFar(raw, CoachPrompt.MaxAnswer); i++) { Pump(); Thread.Sleep(1); } Settle(w); }
        var words = Answer(GoalsAgainst);
        ScreenshotTests.Keep(w, "stream-01-asked");
        Shows(words[..14]); Assert.Equal("At 0:41 you", bubble.Text);
        ScreenshotTests.Keep(w, "stream-02-first-words");
        Shows(words[..150]);
        ScreenshotTests.Keep(w, "stream-03-growing");
        ai!.Ends(words); Settle(w);
        ScreenshotTests.Keep(w, "stream-04-complete");
        Assert.Equal((words, true), (bubble.Text, bubble.Ready));
        vm.Question = OnMe; vm.SendQuestionCommand.Execute(null); Settle(w);
        bubble = vm.Talk.OfType<TalkAnswer>().Last();
        Shows(Answer(OnMe)[..90]);
        ai.Fails(TakeState.Failed); Settle(w);
        ScreenshotTests.Keep(w, "stream-05-broken-off");
        Assert.Equal("The rest of the answer never came.", bubble.Note);
        w.Close();
    });

    /// <summary>The same while Rocket League runs: asked during the game, and an answer that was coming in when it started. Only the bubble changes.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task The_stages_of_an_answer_in_a_game_render(bool carried) => Ui(() =>
    {
        var clock = Now.AddMinutes(4);
        var vm = Vm(running: !carried, pump: Pump, then: () => clock);
        Reply? ai = null;
        vm.AskQuestion = (_, _, f, ct) => (ai = new(f, ct)).Task;
        var w = Open(vm);
        vm.Question = GoalsAgainst; vm.SendQuestionCommand.Execute(null); Settle(w);
        var bubble = vm.Talk.OfType<TalkAnswer>().Single();
        void Shows(string raw) { ai!.Says(raw); for (var i = 0; i < 4000 && bubble.Text != CoachPrompt.SoFar(raw, CoachPrompt.MaxAnswer); i++) { Pump(); Thread.Sleep(1); } Settle(w); }
        var (words, name) = (Answer(GoalsAgainst), carried ? "stream-carried" : "stream-in-game");
        if (carried) { Shows(words[..14]); clock = clock.AddSeconds(3); vm.GameRunning = true; Settle(w); }
        List<TalkItem> order = [.. vm.Talk];
        Assert.Same(bubble, order[^1]);
        Assert.Equal(carried, order.OfType<TalkNow>().Any());
        ScreenshotTests.Keep(w, $"{name}-1-{(carried ? "start" : "waiting")}");
        Shows(words[..150]);
        Assert.Equal(order, vm.Talk);
        ScreenshotTests.Keep(w, $"{name}-2-growing");
        ai!.Ends(words); Settle(w);
        Assert.Equal((words, true), (bubble.Text, bubble.Ready));
        vm.Refresh(); Settle(w);
        Assert.Equal(order, vm.Talk);
        ScreenshotTests.Keep(w, $"{name}-3-complete");
        w.Close();
    });

    [Fact]
    public Task A_growing_bubble_looks_like_a_finished_one() => Ui(() =>
    {
        var n = new Night(running: false);
        n.Sums[0].Ends("One win.");
        var ai = n.Ask(GoalsAgainst);
        var w = Open(n.Vm);
        ai.Says(Answer(GoalsAgainst)[..120]); Settle(w);
        ScreenshotTests.Keep(w, "stream-growing");
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<ProgressBar>(), b => b.IsEffectivelyVisible); // the keyboard says that there is more
        Assert.True(In<CouchDebrief.App.John.JohnView>(w, "John").Typing);
        ai.Fails(TakeState.Failed); Settle(w);
        ScreenshotTests.Keep(w, "stream-broken-off");
        Assert.False(In<CouchDebrief.App.John.JohnView>(w, "John").Typing);
        var words = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("words") && t.DataContext is TalkAnswer);
        var note = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "The rest of the answer never came.");
        Assert.True(note.TranslatePoint(default, w)!.Value.Y >= words.TranslatePoint(new(0, words.Bounds.Height), w)!.Value.Y);
        w.Close();
    });
}
