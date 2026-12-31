using CouchDebrief.Core;

namespace CouchDebrief.Tests;

public class ReplayWatchTests
{
    static readonly TimeSpan Never = TimeSpan.FromHours(1); // tests drive Notice and Flush themselves

    static GameDefinition Game(string folder) => new("Test", "nope", folder, "*.replay");

    static (ReplayWatch Watch, List<GameWatcher> Created) Make(Func<bool> running)
    {
        var created = new List<GameWatcher>();
        var watch = new ReplayWatch(Never, CancellationToken.None, g =>
        {
            // Ends with the token, as the wait for the real process does: a stopped watcher that still waits spins on a pool thread for the rest of the run.
            var w = new GameWatcher(g, running, ct => Task.Delay(Timeout.Infinite, ct), TimeSpan.Zero);
            created.Add(w);
            return w;
        });
        return (watch, created);
    }

    [Fact]
    public void Same_folder_keeps_the_watcher()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var (watch, created) = Make(() => false);
        using var _ = watch;

        Assert.True(watch.Watch(Game(dir)));
        Assert.False(watch.Watch(Game(dir)));
        Assert.Single(created);
    }

    [Fact]
    public void New_folder_swaps_the_watcher_and_silences_the_old_one()
    {
        var oldDir = Directory.CreateTempSubdirectory().FullName;
        var newDir = Directory.CreateTempSubdirectory().FullName;
        var (watch, created) = Make(() => false); // no real folder watcher: on its own thread it could notice the file first, and the test's Notice would be no news
        using var _ = watch;
        var saved = new List<string>();
        watch.ReplaySaved += saved.Add;
        var appeared = new List<string>();
        watch.ReplayAppeared += (path, _) => appeared.Add(path);

        watch.Watch(Game(oldDir));
        created[0].Started(DateTime.UtcNow);
        Assert.True(watch.Watch(Game(newDir)));
        Assert.Equal(2, created.Count);
        created[1].Started(DateTime.UtcNow);
        Assert.Same(created[1], watch.Current);

        var stale = Path.Combine(oldDir, "a.replay");
        File.WriteAllText(stale, "x");
        var fresh = Path.Combine(newDir, "b.replay");
        File.WriteAllText(fresh, "x");
        var later = DateTime.UtcNow.AddMinutes(1);
        created[0].Notice(stale); // stopped watcher still hearing its folder
        created[0].Flush(later);
        created[1].Notice(fresh);
        created[1].Flush(later);

        Assert.Equal([fresh], saved);
        Assert.Equal([fresh], appeared);
    }

    [Fact]
    public void Restart_while_the_game_runs_does_not_announce_it_again()
    {
        var (watch, _) = Make(() => true);
        using var __ = watch;
        var changes = new List<bool>();
        watch.GameRunningChanged += changes.Add;

        watch.Watch(Game(Directory.CreateTempSubdirectory().FullName)); // first poll: game running
        watch.Watch(Game(Directory.CreateTempSubdirectory().FullName)); // new watcher sees it running too

        Assert.Equal([true], changes);
    }

    [Fact]
    public void Each_new_folder_starts_its_scan_and_cancels_the_previous_one()
    {
        var (watch, _) = Make(() => false);
        var started = new List<(string Folder, CancellationToken Token)>();
        watch.Started += (g, ct) => started.Add((g.ReplayFolder, ct));

        watch.Watch(Game("a"));
        watch.Watch(Game("a")); // same folder: no second scan
        Assert.Single(started);
        Assert.False(started[0].Token.IsCancellationRequested);

        watch.Watch(Game("b"));
        Assert.Equal(["a", "b"], started.Select(s => s.Folder));
        Assert.True(started[0].Token.IsCancellationRequested);
        Assert.False(started[1].Token.IsCancellationRequested);

        watch.Dispose();
        Assert.True(started[1].Token.IsCancellationRequested);
    }

    [Fact]
    public void Missing_folder_does_not_throw()
    {
        var (watch, _) = Make(() => true);
        using var _w = watch;
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.True(watch.Watch(Game(missing)));
        watch.Current!.Notice(Path.Combine(missing, "x.replay"));
        watch.Current!.Flush(DateTime.UtcNow);
        Assert.True(watch.Watch(Game("bad|<>folder")));
        watch.Current!.Flush(DateTime.UtcNow);
    }
}
