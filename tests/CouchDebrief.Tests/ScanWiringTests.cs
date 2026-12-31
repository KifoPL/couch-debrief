using System.Diagnostics;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.GoalFixture;

namespace CouchDebrief.Tests;

/// <summary>
/// The app's own scan and live reads (App.axaml.cs) under a 15-game goal, with only the replay parser faked: no scan that was cut
/// short may decide a verdict, and none may hold it up for the rest of the run.
/// </summary>
[Collection(HeadlessUi.Name)]
public class ScanWiringTests
{
    /// <summary>An app of its own with a goal 13 games in. "13.replay" and "14.replay" are the last two games.</summary>
    sealed class Rig : IDisposable
    {
        public readonly CouchDebrief.App.App App = new();
        public readonly MainViewModel Vm;
        public readonly string Folder = Directory.CreateTempSubdirectory("cd-scan").FullName;
        public int Scans, Takes, Verdicts; // tries at the folder, and what the coach was asked

        public Rig(string? player)
        {
            var history = Before();
            var store = GoalStore.InMemory();
            Running(played: 13, history: history, store: store);
            // Unread settings are never saved, so the real settings file stays out of this.
            App._vm = Vm = new MainViewModel(new Settings { PlayerId = player, AiModel = "x", AiKeyProtected = "x", Unread = true })
            {
                History = history, SavedGoal = store, Clock = () => Now, Analyze = (path, ct) => Task.Run(() => App.AnalyzeAsync(path, ct), ct),
                AskCoach = (_, _, _) => { Takes++; return Task.FromResult("Call it."); },
                AskGoal = (_, _) => { Verdicts++; return Task.FromResult("Good."); },
            };
            App.CanRead = () => { Scans++; return true; };
            App.FindPlayer = (_, _) => Task.FromResult<string?>("epic:k");
            App.ReadReplay = (path, _, _) => Task.FromResult<RocketLeagueMetrics?>(
                GoalGame(Story.Improved, int.Parse(Path.GetFileNameWithoutExtension(path))) with { File = Path.GetFileName(path) });
        }

        public string Save(int game)
        {
            var path = Path.Combine(Folder, $"{game}.replay");
            File.WriteAllText(path, "");
            return path;
        }

        public void Scan(CancellationToken ct = default)
        {
            App._watched = (new GameDefinition("Rocket League", "RocketLeague", Folder, "*.replay"), ct);
            App.Scan();
        }

        /// <summary>The scan runs on the thread pool, which the test classes running beside this one can keep busy for many seconds on a small machine.</summary>
        public static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

        public static void Until(Func<bool> done)
        {
            for (var since = Stopwatch.StartNew(); !done() && since.Elapsed < Patience;) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
            Assert.True(done(), $"Not done after {Patience}; the pool has {ThreadPool.ThreadCount} threads and {ThreadPool.PendingWorkItemCount} items waiting.");
        }

        /// <summary>Until the scan is over and what it posted has run.</summary>
        public void Settle() { Until(() => App._backfill.IsCompleted); Dispatcher.UIThread.RunJobs(); }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    static Task Ui(Action test) => ScreenshotTests.Session.Dispatch(test, CancellationToken.None);

    [Theory]
    [InlineData("nobody clear", null)]
    [InlineData("newest unreadable", null)]
    [InlineData("folder locked", "epic:k")]
    public Task A_scan_that_got_nowhere_is_tried_again_at_the_next_saved_replay(string why, string? player) => Ui(() =>
    {
        using var rig = new Rig(player);
        var (find, can) = (rig.App.FindPlayer, rig.App.CanRead);
        if (why == "nobody clear") rig.App.FindPlayer = (_, _) => Task.FromResult<string?>(null);
        if (why == "newest unreadable") rig.App.FindPlayer = (_, _) => Task.FromException<string?>(new InvalidOperationException("broken"));
        if (why == "folder locked") rig.App.CanRead = () => { can(); throw new UnauthorizedAccessException(); };
        rig.Save(13);
        Assert.False(rig.Vm.HistoryRead); // as the app starts
        rig.Scan();
        rig.Settle();
        Assert.False(rig.Vm.HistoryRead);
        Assert.Equal(1, rig.Scans); // and it does not go round by itself

        (rig.App.FindPlayer, rig.App.CanRead) = (find, can);
        var saving = rig.Vm.OnReplaySaved(rig.Save(14));
        Rig.Until(() => saving.IsCompleted && rig.Scans == 2);
        rig.Settle();
        Assert.True(rig.Vm.HistoryRead);
        Assert.Equal(GoalStage.Verdict, rig.Vm.GoalStage);
        Assert.Contains("13.replay", rig.Vm.SavedGoal.Goal!.Games.Select(g => g.File)); // only the second scan read this one
        Assert.Equal((2, 1, 1), (rig.Scans, rig.Takes, rig.Verdicts));
    });

    [Fact]
    public Task A_replay_saved_while_the_scan_reads_it_leaves_that_scan_alone_and_counts_once() => Ui(() =>
    {
        using var rig = new Rig("epic:k");
        File.SetLastWriteTimeUtc(rig.Save(13), DateTime.UtcNow.AddMinutes(-10));
        var newest = rig.Save(14); // the scan reads this one first
        var (read, gate, reads) = (rig.App.ReadReplay, new TaskCompletionSource(), 0);
        rig.App.ReadReplay = async (path, id, ct) =>
        {
            if (Interlocked.Increment(ref reads) == 1) await gate.Task.WaitAsync(ct);
            return await read(path, id, ct);
        };
        rig.Scan();
        Rig.Until(() => Volatile.Read(ref reads) == 1);
        var saving = rig.Vm.OnReplaySaved(newest);
        Rig.Until(() => saving.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((1, false, GoalStage.Running), (rig.Scans, rig.Vm.HistoryRead, rig.Vm.GoalStage));

        gate.SetResult();
        rig.Settle();
        Assert.Equal((3, 1, true, GoalStage.Verdict), (reads, rig.Scans, rig.Vm.HistoryRead, rig.Vm.GoalStage)); // 14 twice, 13 once
        Assert.Equal(15, rig.Vm.SavedGoal.Goal!.Games.Select(g => g.File).Distinct().Count());
        Assert.Single(rig.Vm.Replays);
        Assert.Equal((1, 1), (rig.Takes, rig.Verdicts));
    });

    /// <summary>A replay folder that goes away during the scan (a drive, a sync tool) is not a folder of bad replays: they are read when it is back.</summary>
    [Fact]
    public Task Replays_that_vanish_during_the_scan_are_read_when_they_are_back() => Ui(() =>
    {
        using var rig = new Rig("epic:k");
        var (path, read) = (rig.Save(13), rig.App.ReadReplay);
        rig.App.ReadReplay = (p, _, _) => { File.Delete(p); throw new FileNotFoundException(p); };
        rig.Scan();
        rig.Settle();
        Assert.False(rig.Vm.History.Knows(path));

        rig.App.ReadReplay = read;
        rig.Save(13);
        rig.Scan();
        rig.Settle();
        Assert.True(rig.Vm.History.Holds("13.replay"));
    });

    [Fact]
    public Task A_folder_that_stays_locked_gets_one_try_per_saved_replay() => Ui(() =>
    {
        using var rig = new Rig("epic:k");
        var can = rig.App.CanRead;
        rig.App.CanRead = () => { can(); throw new UnauthorizedAccessException(); };
        rig.Scan();
        rig.Settle();
        foreach (var game in new[] { 13, 14 })
        {
            var saving = rig.Vm.OnReplaySaved(rig.Save(game));
            Rig.Until(() => saving.IsCompleted && rig.Scans == game - 11);
            rig.Settle();
            for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
            Assert.Equal(game - 11, rig.Scans);
        }
        Assert.Equal((GoalStage.Running, "15 of 15 games"), (rig.Vm.GoalStage, rig.Vm.GoalCount));
    });

    /// <summary>The scan ends between the live read and its look at the scan: what the scan has to say comes first.</summary>
    [Fact]
    public Task A_scan_that_ends_right_after_a_live_read_is_not_repeated() => Ui(() =>
    {
        using var rig = new Rig("epic:k");
        rig.Save(13);
        var read = rig.App.ReadReplay;
        using var reading = new ManualResetEventSlim();
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.App.ReadReplay = async (path, id, ct) =>
        {
            if (path.EndsWith("13.replay", StringComparison.Ordinal)) { reading.Set(); await go.Task; }
            return await read(path, id, ct);
        };
        rig.Scan();
        Assert.True(reading.Wait(Rig.Patience));
        var live = rig.Save(14);
        // The UI thread is held here, so everything both of them post waits in line.
        Assert.True(Task.Run(() => rig.App.AnalyzeAsync(live, default)).Wait(Rig.Patience));
        go.SetResult();
        Assert.True(rig.App._backfill.Wait(Rig.Patience));
        for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.Equal((true, 1), (rig.Vm.HistoryRead, rig.Scans));
    });

    [Fact]
    public Task A_new_scan_opens_the_history_and_only_a_finished_one_closes_it() => Ui(() =>
    {
        using var rig = new Rig("epic:k");
        rig.Scan(); // an empty folder: nothing to read is all read
        rig.Settle();
        Assert.True(rig.Vm.HistoryRead);

        rig.Save(13);
        rig.Save(14);
        var read = rig.App.ReadReplay;
        var reading = false;
        rig.App.ReadReplay = async (_, _, ct) => { reading = true; await Task.Delay(Timeout.Infinite, ct); return null; };
        using var folder = new CancellationTokenSource();
        rig.Scan(folder.Token);
        Rig.Until(() => reading);
        Assert.False(rig.Vm.HistoryRead);
        folder.Cancel(); // another folder was picked
        rig.Settle();
        Assert.Equal((false, null, GoalStage.Running), (rig.Vm.HistoryRead, rig.Vm.Scan, rig.Vm.GoalStage));

        rig.App.ReadReplay = read;
        rig.Scan();
        rig.Settle();
        Assert.Equal((true, GoalStage.Verdict), (rig.Vm.HistoryRead, rig.Vm.GoalStage));
    });
}
