using CouchDebrief.Core;

namespace CouchDebrief.Tests;

public class GameWatcherTests
{
    [Fact]
    public void Reports_only_new_settled_replays_while_game_runs()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "old.replay"), "x");
        var running = false;
        var watcher = new GameWatcher(new("Test", "nope", dir, "*.replay"), () => running, TimeSpan.FromSeconds(5));
        var saved = new List<string>();
        watcher.ReplaySaved += saved.Add;

        var now = DateTime.UtcNow;
        running = true;
        watcher.Tick(now);                       // game starts: old.replay is history
        var fresh = Path.Combine(dir, "new.replay");
        File.WriteAllText(fresh, "x");
        watcher.Tick(DateTime.UtcNow);           // still being written
        Assert.Empty(saved);

        watcher.Tick(DateTime.UtcNow.AddSeconds(10));
        watcher.Tick(DateTime.UtcNow.AddSeconds(20)); // no double report
        Assert.Equal([fresh], saved);
    }

    [Fact]
    public void Coach_keeps_the_Debrief_surname()
    {
        Assert.Equal("John Debrief", new Settings().CoachName);
        Assert.Equal("Agnes Debrief", new Settings { CoachFirstName = " Agnes " }.CoachName);
        Assert.Equal("John Debrief", new Settings { CoachFirstName = "" }.CoachName);
    }
}
