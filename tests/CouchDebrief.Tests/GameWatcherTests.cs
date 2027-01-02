using CouchDebrief.Core;

namespace CouchDebrief.Tests;

public class GameWatcherTests
{
    [Fact]
    public void Reports_only_new_settled_replays_while_game_runs()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var old = Path.Combine(dir, "old.replay");
        File.WriteAllText(old, "x");
        File.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite), TimeSpan.FromSeconds(5));
        var saved = new List<string>();
        watcher.ReplaySaved += saved.Add;

        watcher.Started(DateTime.UtcNow);
        watcher.Notice(old);                         // an older replay touched: not news
        var fresh = Path.Combine(dir, "new.replay");
        File.WriteAllText(fresh, "x");
        watcher.Notice(fresh);
        watcher.Flush(DateTime.UtcNow);              // still being written
        Assert.Empty(saved);

        watcher.Flush(DateTime.UtcNow.AddSeconds(10));
        watcher.Notice(fresh);
        watcher.Flush(DateTime.UtcNow.AddSeconds(20)); // no double report
        Assert.Equal([fresh], saved);
    }

    /// <summary>Steam switches accounts while the game runs: a folder full of old replays is there at once, each a new file with its old write time.</summary>
    [Fact]
    public void Old_replays_put_back_at_once_are_not_news()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite), TimeSpan.FromSeconds(5));
        List<string> appeared = [], saved = [];
        watcher.ReplayAppeared += (path, _) => appeared.Add(path);
        watcher.ReplaySaved += saved.Add;
        watcher.Started(DateTime.UtcNow);
        for (var i = 0; i < 97; i++)
        {
            var old = Path.Combine(dir, $"{i}.replay");
            File.WriteAllText(old, "x");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3 - i));
        }
        watcher.Rescan();
        var late = Path.Combine(dir, "late.replay"); // one the player saves from the match history: written now
        File.WriteAllText(late, "x");
        watcher.Notice(late);
        watcher.Flush(DateTime.UtcNow.AddSeconds(10));
        Assert.Equal([late], appeared);
        Assert.Equal([late], saved);
    }

    [Fact]
    public void A_new_replay_is_announced_at_once_and_only_once()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var old = Path.Combine(dir, "old.replay");
        File.WriteAllText(old, "x");
        File.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite), TimeSpan.FromSeconds(5));
        List<string> appeared = [], saved = [];
        watcher.ReplayAppeared += (path, written) => { appeared.Add(path); Assert.Equal(File.GetLastWriteTimeUtc(path), written); };
        watcher.ReplaySaved += saved.Add;
        watcher.Started(DateTime.UtcNow);

        var fresh = Path.Combine(dir, "new.replay");
        watcher.Notice(old);
        watcher.Notice(fresh); // gone again before anyone looked
        Assert.Empty(appeared);
        File.WriteAllText(fresh, "x");
        watcher.Notice(fresh);
        watcher.Notice(fresh); // still growing
        Assert.Equal([fresh], appeared);
        Assert.Empty(saved);
        watcher.Flush(DateTime.UtcNow.AddSeconds(10));
        Assert.Equal([fresh], saved); // that one still waits for the whole file
    }

    [Fact]
    public async Task Two_flushes_at_once_report_each_replay_once()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite), TimeSpan.Zero);
        var saved = new System.Collections.Concurrent.ConcurrentQueue<string>();
        watcher.ReplaySaved += saved.Enqueue;
        watcher.Started(DateTime.UtcNow);
        var files = Enumerable.Range(0, 300).Select(i => Path.Combine(dir, $"{i}.replay")).ToList();
        foreach (var f in files) { File.WriteAllText(f, "x"); watcher.Notice(f); }

        var later = DateTime.UtcNow.AddMinutes(1);
        await Task.WhenAll([.. Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() => watcher.Flush(later), TaskCreationOptions.LongRunning))]);
        Assert.Equal(files.Order(), saved.Order());
    }

    [Fact]
    public async Task Sees_a_replay_land_and_the_game_close_without_polling()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var exited = new TaskCompletionSource();
        var checks = 0;
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => { checks++; return true; }, _ => exited.Task, TimeSpan.FromMilliseconds(200));
        var saved = new TaskCompletionSource<string>();
        var running = new List<bool>();
        watcher.ReplaySaved += p => saved.TrySetResult(p);
        watcher.GameRunningChanged += running.Add;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = watcher.RunAsync(TimeSpan.FromHours(1), cts.Token);

        var fresh = Path.Combine(dir, "game.replay");
        await File.WriteAllTextAsync(fresh, "x", cts.Token);
        Assert.Equal(fresh, await saved.Task.WaitAsync(cts.Token));
        Assert.Equal(1, checks); // looked for the game once; nothing while it runs

        exited.SetResult();
        await Task.Delay(100, cts.Token);
        Assert.Equal([true, false], running);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task Sees_the_first_replay_when_the_folder_does_not_exist_yet()
    {
        var dir = Path.Combine(Directory.CreateTempSubdirectory().FullName, "Demos"); // the game makes it on the first save
        var exited = new TaskCompletionSource();
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => true, _ => exited.Task, TimeSpan.FromMilliseconds(200));
        var saved = new TaskCompletionSource<string>();
        watcher.ReplaySaved += p => saved.TrySetResult(p);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = watcher.RunAsync(TimeSpan.FromHours(1), cts.Token);

        while (!Directory.Exists(dir)) await Task.Delay(10, cts.Token);
        var first = Path.Combine(dir, "first.replay");
        await File.WriteAllTextAsync(first, "x", cts.Token);
        Assert.Equal(first, await saved.Task.WaitAsync(cts.Token));

        exited.SetResult();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public void A_rescan_of_a_folder_that_is_gone_does_nothing()
    {
        var gone = Path.Combine(Directory.CreateTempSubdirectory().FullName, "unplugged");
        var watcher = new GameWatcher(new("Test", "nope", gone, "*.replay"), () => true, _ => Task.Delay(Timeout.Infinite));
        watcher.Rescan(); // threw DirectoryNotFoundException on a thread-pool thread, ending the app
    }

    [Fact]
    public void Coach_keeps_the_Debrief_surname()
    {
        Assert.Equal("John Debrief", new Settings().CoachName);
        Assert.Equal("Agnes Debrief", new Settings { CoachFirstName = " Agnes " }.CoachName);
        Assert.Equal("John Debrief", new Settings { CoachFirstName = "" }.CoachName);
    }
}
