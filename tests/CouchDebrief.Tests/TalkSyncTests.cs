using System.Reflection;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The conversation is brought up to date only when something it shows changed (see <see cref="TalkCostTests"/>). Whatever happens, it must then say
/// the same as one built from scratch, without the every-minute refresh.</summary>
[Collection(HeadlessUi.Name)]
public class TalkSyncTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    static string Line(TalkItem t) => string.Join(" | ", t.GetType().Name, t.At.ToString("dd HH:mm"), t.Text, t.Spoken, t.Note, t.Action, $"ready {t.Ready} last {t.Last} key {t.KeyAction} moves {t.Moves} download {(t.Downloads ? t.Percent : null)}",
        t switch
        {
            TalkTake k => $"{k.Label} verdict {k.ShowsVerdict} below {k.LinksBelow} beside {k.LinksBeside} share {k.CanShare} goals {k.HasGoals}",
            TalkSummary s => $"{s.When} {s.Record} share {s.CanShare}",
            _ => "",
        });

    /// <summary>One reply on its way: its pieces come on another thread, and every word names it.</summary>
    sealed class Reply(int id, string about, Action<string> soFar) : TaskCompletionSource<string>
    {
        string _raw = "";
        public int Id => id;
        public string About => about;
        public void Says(string more, bool again = false) { _raw = again ? more : _raw + more; var raw = _raw; System.Threading.Tasks.Task.Run(() => soFar(raw)).Wait(); }
        public string Whole => $"{_raw}r{id}.".Trim();
    }

    /// <summary>A coach whose replies come when the test says so.</summary>
    sealed class Night
    {
        public readonly FakeTime Time = new();
        /// <summary>Every reply that is over, done, failed or dropped: what still comes from it must reach nothing.</summary>
        public readonly List<Reply> Over = [];
        /// <summary>The complete texts; nothing else may be kept or sent to the AI.</summary>
        public readonly HashSet<string> Complete = [];
        readonly Dictionary<int, object> _bubble = [];
        readonly Dictionary<object, List<long>> _grew = [];
        readonly HashSet<TalkItem> _watched = [];
        readonly List<string> _wrong = [];
        int _ids;
        public DateTime Clock = AskFixture.Now;
        /// <summary>When Rocket League's process started. It stays the same when the game was only missed for a moment.</summary>
        public DateTime? Started;
        public readonly GameHistory History = GameHistory.InMemory();
        public readonly InMemoryDebriefStore Words = new();
        public readonly List<TaskCompletionSource<RocketLeagueMetrics?>> Reads = [];
        public readonly List<Reply> Takes = [], Sums = [], Answers = [];
        public readonly List<TaskCompletionSource> Waits = [];
        public readonly CopilotRuntime Runtime = new() { Stage = RuntimeStage.Missing, IsOnDisk = () => false, Fetch = (_, _) => new TaskCompletionSource().Task };
        public readonly MainViewModel Vm;
        readonly Dictionary<string, object?> _told = [];
        static readonly string[] Lines = [nameof(MainViewModel.NoGamesYet), nameof(MainViewModel.TalkEmpty), nameof(MainViewModel.GoalLineShows), nameof(MainViewModel.GoalLine),
            nameof(MainViewModel.CoachFirst), nameof(MainViewModel.SwitchName)];

        static Task<T> Later<T>(List<TaskCompletionSource<T>> all) { var t = new TaskCompletionSource<T>(); all.Add(t); return t.Task; }
        Task<string> Asked(List<Reply> all, string about, Action<string> soFar, CancellationToken stop)
        {
            var t = new Reply(++_ids, about, soFar);
            all.Add(t);
            stop.Register(() => { if (t.TrySetCanceled(stop)) { all.Remove(t); Over.Add(t); } });
            return t.Task;
        }

        public Night()
        {
            for (var i = 30; i > 0; i--)
            {
                var g = AskFixture.Game(Clock.AddHours(-11 * i), i % 2 == 0, i % 2 == 0 ? "3-1" : "1-3") with { Overtime = null };
                History.Add(g, Clock.AddHours(-11 * i));
                if (i <= 6) Words.Save(new GameDebrief(g.File, Clock.AddHours(-11 * i), g.Result, $"Old take {i}."));
            }
            Vm = new MainViewModel(AskFixture.WithKey)
            {
                History = History, HistoryRead = true, Debriefs = Words, Clock = () => Clock, GameStartedAt = () => Started, Runtime = Runtime, TakeTimeout = TimeSpan.FromHours(1),
                Analyze = (_, _) => Later(Reads), AskCoach = (g, f, ct) => Asked(Takes, g.File, f, ct), AskSession = (_, f, ct) => Asked(Sums, "session", f, ct), Time = Time,
                AskQuestion = (q, earlier, f, ct) => { Assert.All(earlier, e => Assert.Contains(e.Answer, Complete)); return Asked(Answers, q, f, ct); },
                Wait = (_, _) => { var t = new TaskCompletionSource(); Waits.Add(t); return t.Task; }, OpenUrl = _ => { },
            };
            Vm.PropertyChanged += (_, e) => { if (Lines.Contains(e.PropertyName)) _told[e.PropertyName!] = Read(e.PropertyName!); };
            Vm.Refresh();
        }

        object? Read(string name) => typeof(MainViewModel).GetProperty(name)!.GetValue(Vm);
        int Reading => (int)typeof(MainViewModel).GetField("_analysing", Hidden)!.GetValue(Vm)!;

        /// <summary>Runs what is due; a read game goes over another thread to be saved.</summary>
        public void Pump()
        {
            for (var i = 0; i < 500; i++) { Dispatcher.UIThread.RunJobs(); if (i > 0 && Reading <= Reads.Count) break; Thread.Sleep(1); }
            Dispatcher.UIThread.RunJobs();
        }

        public void Save() { Clock = Clock.AddMinutes(1); _ = Vm.OnReplaySaved($"{Reads.Count}"); Pump(); }
        public RocketLeagueMetrics Played(bool win = true) => AskFixture.Game(Clock.AddMinutes(-6), win, win ? "2-1" : "1-4");
        public static T Pop<T>(List<T> all, int at = 0) { var t = all[at]; all.RemoveAt(at); return t; }

        List<string> Now() => [.. Vm.Talk.Select(Line), .. Lines.Select(n => $"{n} = {(_told.TryGetValue(n, out var v) ? v : Read(n))}"), $"news {Vm.HasNews}"];

        /// <summary>A piece is only in the bubble it was asked for, words never go back into another one, and only complete texts are kept.</summary>
        void Belongs()
        {
            Assert.Empty(_wrong);
            foreach (var t in Vm.Talk.Where(t => t is TalkTake or TalkSummary or TalkAnswer))
            {
                if (_watched.Add(t)) t.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TalkItem.Text) && !t.Ready && t.Text.Length > 0 && Vm.GameRunning) Grew(t); };
                var ids = System.Text.RegularExpressions.Regex.Matches(t.Text, @"r(\d+)").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList();
                Assert.True(ids.Count <= 1, $"two replies in one bubble: {t.Text}");
                if (ids is not [var id]) continue;
                Assert.True(t.Ready || _bubble.TryAdd(id, t.Key) || _bubble[id].Equals(t.Key), $"reply {id} is in another bubble: {t.Text}");
                if (Takes.Concat(Sums).Concat(Answers).Concat(Over).FirstOrDefault(r => r.Id == id) is not { } reply) continue;
                Assert.Equal(reply.About, t switch { TalkTake k => k.Entry.Game?.File ?? reply.About, TalkAnswer => (((AskTurn Turn, string))t.Key).Turn.Question, _ => "session" });
                if (t.Ready) Assert.Contains(t.Text, Complete);
                else Assert.False(t is TalkTake { CanShare: true } or TalkSummary { CanShare: true }, "unfinished words can be shared");
            }
            Assert.All(Words.Games().Select(g => g.Take).Concat(Words.Sessions().Select(s => s.Summary)).Concat(Words.Questions().Select(q => (string?)q.Answer)),
                kept => Assert.True(kept is null || kept.StartsWith("Old take") || Complete.Contains(kept), $"kept: {kept}"));
        }
        void Grew(TalkItem t)
        {
            var at = _grew.TryGetValue(t, out var list) ? list : _grew[t] = [];
            at.Add(Time.GetTimestamp());
            // Kept for the next look: thrown here, it would be lost in the task that shows the pieces.
            if (at.Count(a => a > Time.GetTimestamp() - TimeSpan.TicksPerSecond) > 6) _wrong.Add($"too often: {t.Text}"); // one may come from just before the start
        }

        /// <summary>What the conversation says now, against the same built again with nothing remembered.</summary>
        public void Same(string after)
        {
            var says = Now();
            try { Belongs(); }
            catch (Xunit.Sdk.XunitException e) { Assert.Fail($"after {after}\n{e.Message}"); }
            // Every line of the app's own has the coach's present name; the words of a take, summary or answer are his.
            var others = new[] { "Jan", "Ola" }.Concat(Enum.GetValues<CoachId>().Select(c => Coaches.Of(c).Name)).Where(o => o != Vm.Settings.CoachFirst).ToHashSet();
            string[] lines = [.. Vm.Talk.Select(t => t.Note), .. Vm.Talk.Select(t => t.Spoken ?? ""), .. Vm.Replays.Select(r => r.TakeNote), Vm.SummaryNote, Vm.HeroNote, .. Vm.Turns.Select(t => t.Note)];
            Assert.All(lines, l => Assert.False(l.Split(' ', ',', '.', '\'').Any(others.Contains), $"after {after}\nan old name, now {Vm.Settings.CoachFirst}: {l}"));
            var found = typeof(MainViewModel).GetField("_found", Hidden)!;
            found.SetValue(Vm, ((int, List<string>, IReadOnlyDictionary<string, RocketLeagueMetrics>))(-1, [], new Dictionary<string, RocketLeagueMetrics>()));
            typeof(MainViewModel).GetMethod("SyncTalk", Hidden)!.Invoke(Vm, null);
            var should = Now();
            Assert.True(says.SequenceEqual(should), $"after {after}\nsays, but should not:\n  {string.Join("\n  ", says.Except(should))}\nshould say:\n  {string.Join("\n  ", should.Except(says))}");
        }
    }

    static Task Ui(Action body) => ScreenshotTests.Session.Dispatch(body, CancellationToken.None);

    /// <summary>The game was closed and started again before the coach answered: the first save of the new session clears the old list, and the answer then comes.</summary>
    [Fact]
    public Task A_take_that_comes_after_its_game_left_the_list_is_shown_at_once() => Ui(() =>
    {
        var n = new Night();
        n.Started = n.Clock.AddMinutes(-20);
        n.Vm.GameRunning = true;
        n.Save();
        Night.Pop(n.Reads).SetResult(n.Played()); n.Pump();
        n.Vm.GameRunning = false; n.Pump();
        n.Started = n.Clock = n.Clock.AddMinutes(2);
        n.Vm.GameRunning = true; n.Pump();
        n.Save(); // drops the last session from the list
        n.Vm.OpenPiles(); // and folds it in the conversation
        n.Complete.Add("Late, but here.");
        Night.Pop(n.Takes).SetResult("Late, but here."); n.Pump();
        Assert.Contains(n.Vm.Talk.OfType<TalkTake>(), t => t is { Ready: true, Text: "Late, but here." });
        n.Same("the late take");
    });

    [Fact]
    public Task A_recount_puts_overtime_on_takes_of_games_no_longer_listed() => Ui(() =>
    {
        var n = new Night();
        n.Vm.OpenPiles();
        Assert.DoesNotContain(n.Vm.Talk.OfType<TalkTake>(), t => t.Label!.Overtime);
        foreach (var g in n.History.AllGames()) n.History.Add(g with { Overtime = true }, Dashboard.PlayedAt(g)!.Value);
        n.Vm.Refresh(); n.Vm.ShowRecounted(); // as the app does after a recount
        Assert.Equal(6, n.Vm.Talk.OfType<TalkTake>().Count(t => t.Label!.Overtime));
        n.Same("the recount");
    });

    [Fact]
    public Task A_group_of_changes_that_throws_does_not_stop_the_next_one() => Ui(() =>
    {
        var n = new Night();
        void Boom(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ReplayEntry.TakeState)) throw new InvalidOperationException("boom"); }
        n.Started = n.Clock.AddMinutes(-20);
        n.Vm.GameRunning = true;
        n.Save();
        Night.Pop(n.Reads).SetResult(n.Played()); n.Pump();
        var e = n.Vm.Latest!;
        e.PropertyChanged += Boom;
        Assert.Throws<InvalidOperationException>(() => n.Vm.SetTake(e, TakeState.Failed));
        e.PropertyChanged -= Boom;
        n.Same("the throw");
        n.Vm.SetTake(e, TakeState.Timeout);
        Assert.StartsWith("No answer from the AI", n.Vm.Talk.OfType<TalkTake>().Last().Note);
        n.Same("the next change");
    });

    /// <summary>Made-up evenings: after each thing that happens, in any order, nothing in the conversation is out of date.</summary>
    [Fact]
    public Task Whatever_happens_the_conversation_is_up_to_date() => Ui(() =>
    {
        var runs = int.TryParse(Environment.GetEnvironmentVariable("TALK_RUNS"), out var many) ? many : 40;
        List<string> faults = [];
        for (var seed = 0; seed < runs; seed++)
        {
            var (r, n, log) = (new Random(seed), new Night(), new List<string>());
            try { for (var i = 0; i < 40; i++) { log.Add(Step(n, r)); n.Pump(); n.Same(string.Join(", ", log)); } }
            catch (Xunit.Sdk.XunitException e) { faults.Add($"seed {seed}: {e.Message}"); }
        }
        Assert.True(faults.Count == 0, $"{faults.Count} of {runs}\n{string.Join("\n\n", faults.Take(6))}");
    });

    static string Step(Night n, Random r)
    {
        var vm = n.Vm;
        T Any<T>(params T[] of) => of[r.Next(of.Length)];
        Exception Error() => new CoachTakeException(Any(TakeState.Failed, TakeState.Timeout, TakeState.BadKey, TakeState.UsedUp, TakeState.RateLimited, TakeState.NoRuntime), TimeSpan.FromSeconds(2));
        string Reply(List<Reply> all, string what)
        {
            if (all.Count == 0) return $"no {what}";
            var t = Night.Pop(all, r.Next(all.Count));
            n.Over.Add(t);
            if (r.Next(3) == 0) { var e = Error(); t.SetException(e); return $"{what} {t.Id} fails {((CoachTakeException)e).Kind}"; }
            n.Complete.Add(t.Whole);
            t.SetResult(t.Whole);
            return $"{what} {t.Id} comes";
        }
        switch (r.Next(28))
        {
            case 0 or 1: n.Clock = n.Clock.AddMinutes(7); n.Save(); return "a save";
            case 2 or 3:
                if (n.Reads.Count == 0) return "no read";
                var read = Night.Pop(n.Reads, r.Next(n.Reads.Count));
                switch (r.Next(6))
                {
                    case 0: read.SetResult(null); return "not in the replay";
                    case 1: read.SetException(new IOException()); return "unreadable";
                    case 2 when vm.Replays.FirstOrDefault(e => e.Game is not null)?.Game is { } g: read.SetResult(g with { File = $"copy{r.Next()}.replay" }); return "saved twice";
                    default: read.SetResult(n.Played(r.Next(2) == 0)); return "read";
                }
            case 4 or 5: return Reply(n.Takes, "take");
            case 6: return Reply(n.Sums, "summary");
            case 7: return Reply(n.Answers, "answer");
            case 8:
                var same = n.Started is not null && r.Next(3) == 0;
                if (!vm.GameRunning && !same) n.Started = n.Clock;
                vm.GameRunning = !vm.GameRunning;
                return $"running {vm.GameRunning}{(same ? ", the same session" : "")}";
            case 9 when r.Next(6) == 0: n.Clock = n.Clock.AddMinutes(-r.Next(1, 1600)); vm.Refresh(); return "the PC clock is set back";
            case 9: n.Clock = n.Clock.AddMinutes(r.Next(1, 70)); vm.Refresh(); return "time goes by";
            case 10:
                vm.Settings = r.Next(5) switch
                {
                    0 => vm.Settings with { CoachFirstName = Any("Jan", "Ola", "John") },
                    1 => vm.Settings with { Coach = Any(Enum.GetValues<CoachId>()) },
                    2 => vm.Settings with { AiKeyProtected = Any(null, "x") },
                    3 => vm.Settings with { UseCopilot = !vm.Settings.UseCopilot, CopilotTokenProtected = "x" },
                    _ => vm.Settings with { PlayerPronouns = Any(Enum.GetValues<PlayerPronouns>()) },
                };
                return "settings";
            case 11: vm.Update = Any(UpdateStage.None, UpdateStage.Available, UpdateStage.Downloading, UpdateStage.Ready, UpdateStage.Failed); vm.UpdateProgress = r.Next(100); return $"update {vm.Update}";
            case 12: vm.DashboardOpen = !vm.DashboardOpen; return "switch";
            case 13: vm.Question = $"Question {r.Next(1000)}?"; vm.SendQuestionCommand.Execute(null); return "a question";
            case 14: n.Runtime.Stage = Any(Enum.GetValues<RuntimeStage>()); n.Runtime.Percent = r.Next(100); return $"runtime {n.Runtime.Stage}";
            case 15:
                if (n.Waits.Count > 0 && r.Next(2) == 0) { Night.Pop(n.Waits).SetResult(); return "a second"; }
                if (vm.Talk.LastOrDefault(t => t.HasAction && t is not TalkNow) is not { } item) return "no link";
                vm.RunTalkActionCommand.Execute(item);
                return $"link {item.Action}";
            case 16:
                if (vm.SavedGoal.Goal is not null) { vm.ClearGoalCommand.Execute(null); return "the goal ends"; }
                vm.PickGoalCommand.Execute("double_commits"); vm.StartGoalCommand.Execute(null);
                return $"a goal {vm.GoalRunning}";
            case >= 18 and < 24:
                List<Reply> open = [.. n.Takes, .. n.Sums, .. n.Answers];
                if (open.Count == 0) return "no piece";
                var piece = open[r.Next(open.Count)];
                var again = r.Next(8) == 0;
                piece.Says(string.Concat(Enumerable.Range(0, r.Next(1, 4)).Select(_ => $"r{piece.Id} ")) + (r.Next(2) == 0 ? "" : $"r{piece.Id}"[..1]), again);
                return $"a piece of {piece.Id}{(again ? " from the start" : "")}";
            case 24 or 25:
                var by = r.Next(12) == 0 ? 121 : r.Next(1, 12) / 10.0;
                n.Time.Go(TimeSpan.FromSeconds(by), n.Pump);
                return $"{by} s";
            case 26 or 27:
                if (n.Over.Count == 0) return "nothing late";
                n.Pump(); // what was due before
                List<string> before = [.. vm.Talk.Select(Line)];
                foreach (var o in n.Over) o.Says("late late late ");
                n.Pump();
                Assert.Equal(before, vm.Talk.Select(Line));
                return "late pieces";
            default:
                if (r.Next(4) == 0)
                {
                    n.History.SetPlayer($"epic:{r.Next(1000)}");
                    _ = vm.OnPlayerChanged();
                    return "another player";
                }
                foreach (var g in n.History.AllGames().Where(g => g.Overtime is null).Take(9)) n.History.Add(g with { Overtime = true }, Dashboard.PlayedAt(g)!.Value);
                vm.Refresh(); vm.ShowRecounted();
                return "recount";
        }
    }
}
