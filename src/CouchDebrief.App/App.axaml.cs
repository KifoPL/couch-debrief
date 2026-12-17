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
    MainViewModel? _vm;
    SettingsWindow? _settingsWindow;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Settings.Load();
            StartupRegistration.Apply(settings.StartWithWindows);

            _vm = new MainViewModel(settings) { OpenSettings = ShowSettings, Analyze = AnalyzeAsync };
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the window only hides to tray
            desktop.Exit += (_, _) => _cts.Cancel();

            // shortcut: a changed replay folder applies after restart; restart the watcher when that gets annoying
            var watcher = new GameWatcher(RocketLeague.RocketLeague.Definition(settings.ReplayFolderOverride));
            watcher.GameRunningChanged += running => Dispatcher.UIThread.Post(() => _vm.GameRunning = running);
            watcher.ReplaySaved += path => Dispatcher.UIThread.Post(() => _vm.OnReplaySaved(path, _cts.Token));
            _ = watcher.RunAsync(TimeSpan.FromSeconds(5), _cts.Token);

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
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _vm.Settings = _vm.Settings with { PlayerId = found };
                _vm.Settings.Save();
            });
        }
        return await RocketLeague.ReplayAnalyzer.AnalyzeAsync(path, id, ct);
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
