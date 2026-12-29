using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>debriefs.json: what a locked, corrupt, hand-edited or concurrently written file does.</summary>
public class DebriefStoreTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    static string TempPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cd-debriefs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "debriefs.json");
    }

    static string Saved(string path)
    {
        var store = FileDebriefStore.Load("me", path);
        store.Save(new GameDebrief("a.replay", Now, "W", "Clean win."));
        store.Save(new SessionDebrief(Now.AddMinutes(-41), Now, ["a.replay"], 1, 0, "One win."));
        return File.ReadAllText(path);
    }

    /// <summary>A file locked at launch loads empty, and this run never overwrites it.</summary>
    [Fact]
    public void A_locked_file_is_not_overwritten()
    {
        var path = TempPath();
        var before = Saved(path);
        FileDebriefStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            store = FileDebriefStore.Load("me", path);
        Assert.Empty(store.Sessions());

        store.Save(new GameDebrief("b.replay", Now, "L", "Meh."));
        store.Save(new SessionDebrief(Now, Now.AddMinutes(30), ["b.replay"], 0, 1, null));
        store.SetPlayer("someone-else");
        Assert.Equal(before, File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal("One win.", Assert.Single(FileDebriefStore.Load("me", path).Sessions()).Summary);
    }

    /// <summary>
    /// A file held for a moment (a virus scanner reading it) still loads, and a save over it still lands. The hold is let go
    /// the first time the store finds the file busy, not on a timer, so the result does not depend on how fast the machine is.
    /// </summary>
    [Fact]
    public void A_file_held_briefly_still_loads_and_saves()
    {
        var path = TempPath();
        Saved(path);

        FileStream? held = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var busy = 0;
        void LetGo() { busy++; held?.Dispose(); held = null; }

        var store = FileDebriefStore.Load("me", path, LetGo);
        Assert.Equal(1, busy);
        Assert.Equal("One win.", Assert.Single(store.Sessions()).Summary);

        if (!OperatingSystem.IsWindows()) return; // elsewhere a held file can be replaced, so the save never finds it busy
        held = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
        store.Save(new GameDebrief("b.replay", Now, "L", "Meh."));
        Assert.Equal(2, busy);
        Assert.Null(held);
        Assert.Equal("Meh.", FileDebriefStore.Load("me", path).Game("b.replay")?.Take);
        Assert.False(File.Exists(path + ".tmp"));
    }

    /// <summary>A corrupt file is kept as debriefs.json.bad before the first write replaces it.</summary>
    [Fact]
    public void A_corrupt_file_is_backed_up_before_it_is_replaced()
    {
        var path = TempPath();
        const string corrupt = "{ \"Version\": 1, \"Games\": {\"a.replay\": ";
        File.WriteAllText(path, corrupt);
        var store = FileDebriefStore.Load("me", path);
        Assert.Empty(store.Sessions());
        Assert.Equal(corrupt, File.ReadAllText(path + ".bad"));

        store.Save(new GameDebrief("b.replay", Now, "L", "Meh."));
        Assert.Equal("Meh.", FileDebriefStore.Load("me", path).Game("b.replay")!.Take);
        Assert.Equal(corrupt, File.ReadAllText(path + ".bad"));
    }

    /// <summary>Hand-edited or half-written entries load without throwing: case-twin keys, null sessions, null or holey file lists.</summary>
    [Fact]
    public void Hand_edited_entries_are_cleaned_up_on_load()
    {
        var path = TempPath();
        File.WriteAllText(path, """
            { "Version": 1, "PlayerId": "me",
              "Games": {
                "a.replay": { "File": "a.replay", "PlayedAt": "2026-12-17T20:00:00", "Result": "W", "Take": "Old." },
                "A.REPLAY": { "File": "A.REPLAY", "PlayedAt": "2026-12-17T20:00:00", "Result": "W", "Take": "New." },
                "b.replay": null },
              "Sessions": [ null,
                { "Start": "2026-12-16T19:00:00", "End": "2026-12-16T20:00:00", "Files": null, "Wins": 0, "Losses": 0, "Summary": null },
                { "Start": "2026-12-17T19:00:00", "End": "2026-12-17T20:00:00", "Files": ["a.replay", null], "Wins": 1, "Losses": 0, "Summary": "One win." } ] }
            """);
        var store = FileDebriefStore.Load("me", path);
        Assert.Equal("New.", store.Game("a.replay")!.Take);
        Assert.Null(store.Game("b.replay"));
        Assert.Equal(2, store.Sessions().Count);
        Assert.Empty(store.Sessions()[0].Files);
        Assert.Equal(["a.replay"], store.Sessions()[1].Files);
        Assert.False(File.Exists(path + ".bad"));
    }

    /// <summary>Saves from the UI thread and a player set from the scan's thread never lose a write or tear the file.</summary>
    [Fact]
    public void Concurrent_writes_keep_every_save()
    {
        var path = TempPath();
        var store = FileDebriefStore.Load("me", path);
        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            if (i % 20 == 0) store.SetPlayer("me");
            store.Save(new GameDebrief($"{i}.replay", Now, "W", $"Take {i}."));
        });
        var back = FileDebriefStore.Load("me", path);
        for (var i = 0; i < 200; i++) Assert.Equal($"Take {i}.", back.Game($"{i}.replay")?.Take);
        Assert.False(File.Exists(path + ".tmp"));
    }
}
