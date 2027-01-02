using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>What the conversation costs while Rocket League runs: how often it is brought up to date and how often the history is gone through.
/// Counted, not timed, for a pass over a long history compares every game with every other.</summary>
[Collection(HeadlessUi.Name)]
public class TalkCostTests
{
    static readonly DateTime Now = AskFixture.Now;

    sealed class Counted
    {
        public required MainViewModel Vm;
        public int Updates, Reads;
        int _from;
        public void Start() { (Updates, _from) = (0, Vm.History.Reads); }
        public void Stop() => Reads = Vm.History.Reads - _from;
    }

    /// <summary>A running game after 60 older ones, 30 of them with a take on file.</summary>
    static Counted Running(Func<RocketLeagueMetrics, Action<string>, CancellationToken, Task<string>> ask, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        var (history, words) = (GameHistory.InMemory(), new InMemoryDebriefStore());
        for (var i = 60; i > 0; i--)
        {
            var g = DashboardFixture.Game(Now.AddHours(-12 * i), i % 2 == 0);
            history.Add(g, Now.AddHours(-12 * i));
            if (i <= 30) words.Save(new GameDebrief(g.File, Now.AddHours(-12 * i), g.Result, $"Take {i}."));
        }
        var vm = new MainViewModel(AskFixture.WithKey)
        {
            History = history, HistoryRead = true, Debriefs = words, Clock = () => Now, GameStartedAt = () => Now.AddMinutes(-20), GameRunning = true,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(Now.AddMinutes(-int.Parse(path)), true)), AskCoach = ask, Wait = wait ?? ((_, _) => Task.CompletedTask),
        };
        vm.Refresh();
        var c = new Counted { Vm = vm };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.TalkEmpty)) c.Updates++; };
        return c;
    }

    /// <summary>On the UI thread, as in the app: on the thread pool the first tick could run before the saved game was done with its own update.</summary>
    [Fact]
    public Task A_countdown_tick_changes_one_line_and_reads_no_history() => ScreenshotTests.Session.Dispatch(async () =>
    {
        Counted c = null!;
        List<(int Updates, int Reads, string Note)> ticks = [];
        c = Running((_, _, _) => throw new CoachTakeException(TakeState.RateLimited, TimeSpan.FromSeconds(5)), async (_, _) =>
        {
            await Task.Yield();
            c.Stop();
            ticks.Add((c.Updates, c.Reads, c.Vm.Talk.OfType<TalkTake>().Last().Note));
            c.Start();
        });
        await c.Vm.OnReplaySaved("6");
        Assert.Equal(5, ticks.Count);
        Assert.All(ticks.Skip(1), t => Assert.Equal((0, 0), (t.Updates, t.Reads)));
        Assert.Equal(Enumerable.Range(1, 5).Reverse().Select(n => $"The AI says too many requests. Trying again in {n} s."), ticks.Select(t => t.Note));
        return true;
    }, CancellationToken.None);

    [Fact]
    public async Task A_saved_game_updates_the_conversation_once_for_each_thing_that_happens()
    {
        var c = Running((_, _, _) => Task.FromResult("Call it."));
        c.Vm.OpenPiles(); // each of the older games is a session of its own
        c.Start();
        await c.Vm.OnReplaySaved("6");
        c.Stop();
        Assert.Equal("Call it.", c.Vm.Talk.OfType<TalkTake>().Last().Text);
        Assert.Equal(30, c.Vm.Talk.OfType<TalkTake>().Count(t => t.Ready && t.HasLabel && t.Text.StartsWith("Take ")));
        Assert.InRange(c.Updates, 1, 6); // saved, read, compared, asked, read to its end, answered
        Assert.InRange(c.Reads, 1, 6); // five for the comparison and the dashboard, one for the conversation
    }

    [Fact]
    public void A_change_that_touches_no_game_reads_no_history()
    {
        var c = Running((_, _, _) => Task.FromResult("Call it."));
        c.Start();
        c.Vm.DashboardOpen = true;
        c.Vm.DashboardOpen = false;
        c.Vm.Update = UpdateStage.Available;
        c.Stop();
        Assert.Equal(0, c.Reads);
        Assert.InRange(c.Updates, 1, 3);
    }
}
