using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CouchDebrief.Core;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;

namespace CouchDebrief.App;

public partial class App : Application
{
    readonly CancellationTokenSource _cts = new();
    readonly System.Net.Http.HttpClient _http = new();
    MainViewModel? _vm;
    PlayLog? _playLog;
    SettingsWindow? _settingsWindow;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Settings.Load();
            StartupRegistration.Apply(settings.StartWithWindows);

            _playLog = PlayLog.Load();
            var history = RocketLeague.GameHistory.Load(settings.PlayerId);
            _vm = new MainViewModel(settings)
            {
                OpenSettings = ShowSettings, Analyze = AnalyzeAsync, History = history,
                AskCoach = (game, ct) => CoachClient.AskAsync(_http, _vm!.Settings, ApiKeyProtector.Unprotect(_vm.Settings.AiKeyProtected), game, ct,
                    RocketLeague.Baseline.Compare(game, _vm.History.Games())),
                AskSession = (session, ct) => CoachClient.AskSessionAsync(_http, _vm!.Settings, ApiKeyProtector.Unprotect(_vm.Settings.AiKeyProtected), session, ct),
                // shortcut: in memory, so takes and summaries are lost on restart; issue #4 swaps in a file-backed store here
                Debriefs = new RocketLeague.InMemoryDebriefStore(),
            };
            _vm.PlaySessions = _playLog.Sessions;
            _vm.Refresh();
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the window only hides to tray
            desktop.Exit += (_, _) => _cts.Cancel();

            var game = RocketLeague.RocketLeague.Definition(settings.ReplayFolderOverride);
            var watcher = new ReplayWatch(TimeSpan.FromSeconds(5), _cts.Token);
            watcher.GameRunningChanged += running => Dispatcher.UIThread.Post(() =>
            {
                if (running) _playLog.Begin(DateTime.Now); else _playLog.Stop(DateTime.Now);
                _vm.GameRunning = running;
            });
            // Keeps the open play session's end current and lines like "finished 2 minutes ago" fresh.
            DispatcherTimer.Run(() =>
            {
                if (_vm.GameRunning) _playLog.Touch(DateTime.Now);
                _vm.Refresh();
                return true;
            }, TimeSpan.FromMinutes(1));
            watcher.ReplaySaved += path => Dispatcher.UIThread.Post(() => _vm.OnReplaySaved(path, _cts.Token));
            // Each folder gets the startup scan of its older replays; a swap cancels the previous scan and waits
            // for it, so two scans never write the history at once. History dedupes replays it already knows.
            var backfill = Task.CompletedTask;
            watcher.Started += (g, ct) =>
            {
                var previous = backfill;
                backfill = Task.Run(async () =>
                {
                    await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    await BackfillAsync(g, history, ct);
                });
            };
            watcher.Watch(game);
            // A replay folder changed in Settings swaps the watcher; same folder keeps it.
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.Settings))
                    watcher.Watch(RocketLeague.RocketLeague.Definition(_vm.Settings.ReplayFolderOverride));
            };

            if (!Environment.GetCommandLineArgs().Contains(StartupRegistration.MinimizedArg)) ShowMainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }

    async Task<RocketLeague.RocketLeagueMetrics?> AnalyzeAsync(string path, CancellationToken ct)
    {
        var id = _vm!.Settings.PlayerId;
        if (id is null)
        {
            id = await RocketLeague.PlayerIdentity.FindAsync(path, ct: ct);
            if (id is null) return null;
            var found = id;
            _vm.History.SetPlayer(found);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _vm.Settings = _vm.Settings with { PlayerId = found };
                _vm.Settings.Save();
            });
        }
        return await RocketLeague.ReplayAnalyzer.AnalyzeAsync(path, id, ct);
    }

    /// <summary>
    /// Reads replays saved before this run (newest first, last 120 days) into the history, so the dashboard
    /// has something to show on first start. Each replay is parsed once; the cache remembers the rest.
    /// </summary>
    async Task BackfillAsync(GameDefinition game, RocketLeague.GameHistory history, CancellationToken ct)
    {
        try
        {
            var folder = game.ReplayFolder;
            if (!Directory.Exists(folder) || !RocketLeague.Rrrocket.IsAvailable) return;
            var files = new DirectoryInfo(folder).GetFiles(game.ReplayFilter)
                .Where(f => f.LastWriteTime > DateTime.Now.AddDays(-120))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            if (files.Count == 0) return;

            var id = _vm!.Settings.PlayerId ?? await RocketLeague.PlayerIdentity.FindAsync(files[0].FullName, ct: ct);
            if (id is null) return;
            history.SetPlayer(id);
            if (_vm.Settings.PlayerId is null)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _vm.Settings = _vm.Settings with { PlayerId = id };
                    _vm.Settings.Save();
                });

            var added = 0;
            foreach (var f in files.Where(f => !history.Knows(f.Name)))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (await RocketLeague.ReplayAnalyzer.AnalyzeAsync(f.FullName, id, ct) is { } played) history.Add(played, f.LastWriteTimeUtc);
                    else history.Skip(f.Name);
                }
                catch (Exception e) when (e is not OperationCanceledException) { history.Skip(f.Name); }
                if (++added % 10 == 0) { history.Save(); Dispatcher.UIThread.Post(_vm.Refresh); }
            }
            history.Save();
            Dispatcher.UIThread.Post(_vm.Refresh);
        }
        catch (OperationCanceledException) { }
    }

    void ShowMainWindow()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.MainWindow ??= new MainWindow { DataContext = _vm };
        desktop.MainWindow.Show();
        desktop.MainWindow.Activate();
    }

    void ShowSettings()
    {
        if (_vm is null) return;
        if (_settingsWindow is { } open) { open.Activate(); return; }
        var vm = new SettingsViewModel(_vm.Settings);
        _settingsWindow = new SettingsWindow { DataContext = vm };
        vm.Saved += saved =>
        {
            saved.Save();
            StartupRegistration.Apply(saved.StartWithWindows);
            _vm.Settings = saved;
            _settingsWindow?.Close();
        };
        vm.Cancelled += () => _settingsWindow?.Close();
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    void OnTrayClicked(object? sender, EventArgs e) => ShowMainWindow();
    void OnOpenClicked(object? sender, EventArgs e) => ShowMainWindow();
    void OnSettingsClicked(object? sender, EventArgs e) => ShowSettings();

    void OnQuitClicked(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
