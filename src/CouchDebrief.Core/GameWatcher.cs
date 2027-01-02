using System.Diagnostics;

namespace CouchDebrief.Core;

/// <summary>
/// Waits for the game process, and while it runs reports each new replay once its file stops growing.
/// Light on purpose, so it never costs the game a frame: while the game is closed it looks for the process every
/// interval (about a millisecond of work); while it runs it does nothing at all until the replay folder changes
/// (FileSystemWatcher) or the game exits (a wait on the process handle).
/// </summary>
public sealed class GameWatcher(GameDefinition game, Func<bool>? isRunning = null, Func<CancellationToken, Task>? waitForExit = null,
    TimeSpan? settle = null)
{
    readonly Func<bool> _isRunning = isRunning ?? (() => CountProcesses(game.ProcessName) > 0);
    readonly Func<CancellationToken, Task> _waitForExit = waitForExit ?? (ct => WaitForExitAsync(game.ProcessName, ct));
    readonly TimeSpan _settle = settle ?? TimeSpan.FromSeconds(5);
    readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase); // touched, not yet settled; locked
    readonly HashSet<string> _appeared = new(StringComparer.OrdinalIgnoreCase); // under the lock of _pending
    readonly SemaphoreSlim _nudge = new(0);
    DateTime _sinceUtc = DateTime.MaxValue; // replays made before the game started are not news

    public event Action<bool>? GameRunningChanged;
    public event Action<string>? ReplaySaved;
    /// <summary>A new replay file is there, maybe still being written, last written at this time (UTC). <see cref="ReplaySaved"/> follows once it stops growing.</summary>
    public event Action<string, DateTime>? ReplayAppeared;

    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            while (!_isRunning()) await Task.Delay(interval, ct).ConfigureAwait(false);
            Started(DateTime.UtcNow);
            using (var folder = WatchFolder())
            using (var session = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var exit = WaitOrPollAsync(interval, ct);
                while (!exit.IsCompleted)
                {
                    bool waiting;
                    lock (_pending) waiting = _pending.Count > 0;
                    var nudged = _nudge.WaitAsync(waiting ? _settle : Timeout.InfiniteTimeSpan, session.Token);
                    await Task.WhenAny(exit, nudged).ConfigureAwait(false);
                    Flush(DateTime.UtcNow);
                }
                session.Cancel(); // the last wait for a change ends with the game
                await exit.ConfigureAwait(false); // rethrows a cancel
            }
            Flush(DateTime.UtcNow.Add(_settle)); // the game is gone: whatever it wrote is done
            GameRunningChanged?.Invoke(false);
            await Task.Delay(interval, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The game just started (public so tests can drive it without a process).</summary>
    public void Started(DateTime nowUtc)
    {
        _sinceUtc = nowUtc.AddSeconds(-2); // file times are coarse
        lock (_pending) _pending.Clear();
        GameRunningChanged?.Invoke(true);
    }

    /// <summary>A file in the replay folder was made or written to.</summary>
    public void Notice(string path)
    {
        var written = WrittenIfNew(path);
        bool appeared;
        lock (_pending)
        {
            _pending.Add(path);
            appeared = written is not null && _appeared.Add(path);
        }
        _nudge.Release();
        if (appeared) ReplayAppeared?.Invoke(path, written!.Value);
    }

    /// <summary>The game wrote it in this run. Steam puts an account's old replays back as new files with their old write time: those are not news,
    /// the next scan reads them.</summary>
    bool IsNew(FileInfo f) => f.CreationTimeUtc >= _sinceUtc && f.LastWriteTimeUtc >= _sinceUtc;

    /// <summary>When the file was last written; null when it is not there or was made before the game started.</summary>
    DateTime? WrittenIfNew(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f && IsNew(f) ? f.LastWriteTimeUtc : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Reports the touched replays that stopped growing; the rest wait for the next change or check.</summary>
    public void Flush(DateTime nowUtc)
    {
        lock (_seen) FlushLocked(nowUtc); // one at a time: two at once would report a replay twice, or break the set
    }

    void FlushLocked(DateTime nowUtc)
    {
        string[] touched;
        lock (_pending) touched = [.. _pending];
        foreach (var file in touched)
        {
            var settled = false;
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || _seen.Contains(file) || !IsNew(info)) { Drop(file); continue; }
                settled = nowUtc - info.LastWriteTimeUtc >= _settle;
            }
            catch (IOException) { } // still locked by the game: try again later
            catch (UnauthorizedAccessException) { Drop(file); continue; }
            if (!settled) continue;
            Drop(file);
            _seen.Add(file);
            ReplaySaved?.Invoke(file);
        }

        void Drop(string file) { lock (_pending) _pending.Remove(file); }
    }

    FileSystemWatcher? WatchFolder()
    {
        try
        {
            // The game makes the folder on the first saved replay; watch it from the start so that one is seen too.
            Directory.CreateDirectory(game.ReplayFolder);
            var w = new FileSystemWatcher(game.ReplayFolder, game.ReplayFilter)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            w.Created += (_, e) => Notice(e.FullPath);
            w.Changed += (_, e) => Notice(e.FullPath);
            w.Renamed += (_, e) => Notice(e.FullPath);
            // Too many changes at once overflow the watcher's buffer: look at the whole folder instead.
            w.Error += (_, _) => Rescan();
            w.EnableRaisingEvents = true;
            return w;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The watcher lost track (buffer overflow, or the folder went away): look at the whole folder. Runs on a
    /// thread-pool thread, where a throw would end the app, so a folder that is gone (drive unplugged, Documents moved) is skipped.</summary>
    internal void Rescan()
    {
        try { foreach (var f in Directory.EnumerateFiles(game.ReplayFolder, game.ReplayFilter)) Notice(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    async Task WaitOrPollAsync(TimeSpan interval, CancellationToken ct)
    {
        try { await _waitForExit(ct).ConfigureAwait(false); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The process handle could not be opened: fall back to looking now and then.
            while (_isRunning()) await Task.Delay(interval, ct).ConfigureAwait(false);
        }
    }

    static int CountProcesses(string name)
    {
        var all = Process.GetProcessesByName(name);
        foreach (var p in all) p.Dispose();
        return all.Length;
    }

    /// <summary>Waits, without polling, until every copy of the game process has exited.</summary>
    static async Task WaitForExitAsync(string name, CancellationToken ct)
    {
        var all = Process.GetProcessesByName(name);
        try { await Task.WhenAll(all.Select(p => p.WaitForExitAsync(ct))).ConfigureAwait(false); }
        finally { foreach (var p in all) p.Dispose(); }
    }
}
