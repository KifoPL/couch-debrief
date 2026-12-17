using System.Diagnostics;

namespace CouchDebrief.Core;

/// <summary>
/// Waits for the game process, and while it runs reports each new replay once its file stops growing.
/// Polling instead of FileSystemWatcher: the game writes replays in several bursts, and a 5 s poll is plenty.
/// </summary>
public sealed class GameWatcher(GameDefinition game, Func<bool>? isRunning = null, TimeSpan? settle = null)
{
    readonly Func<bool> _isRunning = isRunning ?? (() => Process.GetProcessesByName(game.ProcessName).Length > 0);
    readonly TimeSpan _settle = settle ?? TimeSpan.FromSeconds(5);
    readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    bool _wasRunning;

    public event Action<bool>? GameRunningChanged;
    public event Action<string>? ReplaySaved;

    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Tick(DateTime.UtcNow);
            await Task.Delay(interval, ct).ConfigureAwait(false);
        }
    }

    /// <summary>One poll. Public so tests can drive it without timers.</summary>
    public void Tick(DateTime nowUtc)
    {
        var running = _isRunning();
        if (running != _wasRunning)
        {
            _wasRunning = running;
            if (running) Snapshot(); // replays saved before this session are not news
            GameRunningChanged?.Invoke(running);
        }
        if (!running || !Directory.Exists(game.ReplayFolder)) return;

        foreach (var file in Directory.EnumerateFiles(game.ReplayFolder, game.ReplayFilter))
        {
            if (_seen.Contains(file) || nowUtc - File.GetLastWriteTimeUtc(file) < _settle) continue;
            _seen.Add(file);
            ReplaySaved?.Invoke(file);
        }
    }

    void Snapshot()
    {
        if (!Directory.Exists(game.ReplayFolder)) return;
        foreach (var file in Directory.EnumerateFiles(game.ReplayFolder, game.ReplayFilter)) _seen.Add(file);
    }
}
