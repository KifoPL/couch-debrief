namespace CouchDebrief.Core;

/// <summary>
/// Keeps one <see cref="GameWatcher"/> running and swaps it for a fresh one when the game definition changes
/// (a new replay folder in Settings), so the change applies without restarting the app.
/// </summary>
public sealed class ReplayWatch(TimeSpan interval, CancellationToken appToken, Func<GameDefinition, GameWatcher>? create = null) : IDisposable
{
    readonly Func<GameDefinition, GameWatcher> _create = create ?? (g => new GameWatcher(g));
    volatile GameWatcher? _current;
    CancellationTokenSource? _cts;
    bool _running;

    public GameDefinition? Game { get; private set; }
    public GameWatcher? Current => _current;

    public event Action<bool>? GameRunningChanged;
    public event Action<string>? ReplaySaved;
    public event Action<string, DateTime>? ReplayAppeared;

    /// <summary>
    /// Raised for each newly watched game, with a token cancelled when the game is swapped again, so work tied
    /// to the folder (the scan of older replays) stops with it.
    /// </summary>
    public event Action<GameDefinition, CancellationToken>? Started;

    /// <summary>Starts watching <paramref name="game"/>; returns false when it is already the one watched.</summary>
    public bool Watch(GameDefinition game)
    {
        if (game == Game) return false;
        _cts?.Cancel(); // not disposed: a scan still finishing may hold its token
        Game = game;

        var watcher = _create(game);
        // A stopped watcher can still be mid-poll; only the current one may speak.
        watcher.ReplaySaved += path => { if (watcher == _current) ReplaySaved?.Invoke(path); };
        watcher.ReplayAppeared += (path, written) => { if (watcher == _current) ReplayAppeared?.Invoke(path, written); };
        watcher.GameRunningChanged += running =>
        {
            // The new watcher starts out thinking the game is closed, so a running game is announced again.
            if (watcher != _current || running == _running) return;
            _running = running;
            GameRunningChanged?.Invoke(running);
        };
        _current = watcher;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(appToken);
        _ = RunAsync(watcher, _cts.Token);
        Started?.Invoke(game, _cts.Token);
        return true;
    }

    async Task RunAsync(GameWatcher watcher, CancellationToken ct)
    {
        try { await watcher.RunAsync(interval, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _current = null;
    }
}
