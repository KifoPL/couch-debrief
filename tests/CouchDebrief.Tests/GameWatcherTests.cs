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
    public void Coach_keeps_the_Debrief_surname()
    {
        Assert.Equal("John Debrief", new Settings().CoachName);
        Assert.Equal("Agnes Debrief", new Settings { CoachFirstName = " Agnes " }.CoachName);
        Assert.Equal("John Debrief", new Settings { CoachFirstName = "" }.CoachName);
    }
}
