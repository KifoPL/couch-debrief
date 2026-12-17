using System;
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

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Settings.Load();
            StartupRegistration.Apply(settings.StartWithWindows);

            _vm = new MainViewModel(settings);
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the window only hides to tray
            desktop.Exit += (_, _) => _cts.Cancel();

            var watcher = new GameWatcher(RocketLeague.RocketLeague.Definition(settings.ReplayFolderOverride));
            watcher.GameRunningChanged += running => Dispatcher.UIThread.Post(() => _vm.GameRunning = running);
            watcher.ReplaySaved += path => Dispatcher.UIThread.Post(() => _vm.OnReplaySaved(path));
            _ = watcher.RunAsync(TimeSpan.FromSeconds(5), _cts.Token);

            if (!Environment.GetCommandLineArgs().Contains(StartupRegistration.MinimizedArg)) ShowMainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }

    void ShowMainWindow()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.MainWindow ??= new MainWindow { DataContext = _vm };
        desktop.MainWindow.Show();
        desktop.MainWindow.Activate();
    }

    void OnTrayClicked(object? sender, EventArgs e) => ShowMainWindow();
    void OnOpenClicked(object? sender, EventArgs e) => ShowMainWindow();

    void OnQuitClicked(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
