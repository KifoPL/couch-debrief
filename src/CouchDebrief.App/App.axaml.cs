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
    readonly GitHubDeviceFlow _github;
    readonly ChatGptAuth _chatGpt;
    volatile bool _gptLimit; // the last ChatGPT take hit the plan's limit; Settings says so until a take goes through
    readonly SemaphoreSlim _refreshing = new(1, 1); // a refresh retires the old token pair: never two at once
    internal MainViewModel? _vm;
    double _textScale = 1; // Windows' text size, applied to every window
    bool _installed; // only an installed copy owns the start-with-Windows entry
    PlayLog? _playLog;
    internal SettingsWindow? _settingsWindow;
    SettingsViewModel? _settingsVm;
    // The scan of older replays: the folder it reads, cancelled by a folder swap or a new player pick.
    internal (GameDefinition Game, CancellationToken FolderToken)? _watched;
    CancellationTokenSource? _scan;
    internal Task _backfill = Task.CompletedTask;
    // The replay parser, which tests replace: whether it is there, who "you" are in a replay, and your numbers in it.
    internal Func<bool> CanRead = () => RocketLeague.Rrrocket.IsAvailable;
    internal Func<string, CancellationToken, Task<string?>> FindPlayer = (path, ct) => RocketLeague.PlayerIdentity.FindAsync(path, ct: ct);
    internal Func<string, string, CancellationToken, Task<RocketLeague.RocketLeagueMetrics?>> ReadReplay = RocketLeague.ReplayAnalyzer.AnalyzeAsync;
    (string Folder, IReadOnlyList<RocketLeague.PlayerIdentity.Candidate> Players)? _candidates; // last read, shown while re-reading (~2 s)
    // Rocket League's live events: connected only while the game runs and a feature needs them. Tests replace the setup.
    internal readonly RocketLeague.StatsApiClient _statsApi = new();
    internal Func<Settings, RocketLeague.StatsApiSetup> StatsApiSetup = s => new(RocketLeague.RocketLeague.StatsApiFile(s.ReplayFolderOverride));
    volatile bool _detecting; // the scan is working out who the player is; an open Settings window says "looking"

    public App()
    {
        _github = new GitHubDeviceFlow(_http);
        _chatGpt = new ChatGptAuth(_http);
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindow.Motion = WindowsAnimations(); // off: John holds still
            Accessibility.ApplyContrast(this);
            _textScale = Accessibility.TextScale();
            var settings = Settings.Load();
            var updater = new Updater();
            _installed = updater.IsInstalled;
            StartupRegistration.Apply(settings.StartWithWindows, _installed);

            _playLog = PlayLog.Load();
            _playLog.Log = Log;
            var history = RocketLeague.GameHistory.Load(settings.PlayerId);
            history.Log = Log;
            var words = RocketLeague.FileDebriefStore.Load(settings.PlayerId);
            words.Log = Log;
            var goal = RocketLeague.GoalStore.Load(settings.PlayerId);
            goal.Log = Log;
            var installer = new CopilotInstaller(CopilotCoach.RuntimeRoot, CopilotPackage.Pinned);
            CopilotCoach.RuntimeExe = installer.Exe;
            var runtime = new CopilotRuntime
            {
                Stage = installer.IsInstalled ? RuntimeStage.Ready : RuntimeStage.Missing,
                Declined = settings.CopilotDownloadDeclined,
                Drive = installer.DriveName,
                Fetch = (report, ct) => installer.InstallAsync((stage, percent) => Dispatcher.UIThread.Post(() => report(stage, percent)), ct),
                Delete = () => installer.Remove(CopilotCoach.Loaded),
                Restore = installer.Restore,
                IsOnDisk = () => CopilotCoach.Loaded || installer.IsInstalled,
            };
            _ = installer.SweepAsync(); // other versions, a removed runtime, what a crash left
            _vm = new MainViewModel(settings)
            {
                Runtime = runtime,
                SaveSettings = () => _vm!.Settings.Save(),
                ApplySettings = ApplySettings,
                // Only an installed copy can update; a run from source shows its version and nothing else.
                CheckUpdate = updater.IsInstalled ? updater.Check : null,
                DownloadUpdate = (progress, ct) => updater.Download(p => Dispatcher.UIThread.Post(() => progress(p)), ct),
                ApplyUpdate = updater.ApplyAndRestart,
                AppVersion = updater.Version,
                OpenSettings = OpenSettings,
                OpenSettingsOnKey = OpenSettingsOnKey,
                ApplyStartup = on => { _vm!.Settings.Save(); StartupRegistration.Apply(on, _installed); },
                Analyze = (path, ct) => Task.Run(() => AnalyzeAsync(path, ct), ct), History = history,
                AskCoach = (game, soFar, ct) => CoachClient.AskAsync(_http, _vm!, game, ct, AskCopilot, AskChatGpt, soFar),
                AskSession = (session, soFar, ct) => CoachClient.AskSessionAsync(_http, _vm!.Settings, ApiKeyProtector.Unprotect(_vm.Settings.AiKeyProtected), session, ct,
                    AskCopilot, AskChatGpt, _vm.GoalFix, soFar),
                AskGoal = (goal, ct) => CoachClient.AskGoalAsync(_http, _vm!.Settings, ApiKeyProtector.Unprotect(_vm.Settings.AiKeyProtected), goal, ct,
                    AskCopilot, AskChatGpt),
                AskQuestion = (question, earlier, soFar, ct) => CoachClient.AskQuestionAsync(_http, _vm!.Settings, ApiKeyProtector.Unprotect(_vm.Settings.AiKeyProtected), _vm.Facts(), earlier,
                    question, ct, AskCopilot, AskChatGpt, soFar),
                Debriefs = words,
                SavedGoal = goal,
                GameStartedAt = () => RocketLeagueStartedAt(unreadable: DateTime.Now),
                OpenReplay = OpenReplay,
                Rescan = Scan,
                ReplayPath = file => System.IO.Path.Combine(RocketLeague.RocketLeague.Definition(_vm!.Settings.ReplayFolderOverride).ReplayFolder, file),
            };
            _vm.PlaySessions = _playLog.Sessions;
            _vm.Refresh();
            _vm.Restore(); // the last session, its takes and summary, until Rocket League starts again (or the running one)
            if (TrayIcon.GetIcons(this) is [var tray, ..]) _ = new John.TrayJohn(tray, _vm);
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the window only hides to tray
            desktop.Exit += (_, _) => _cts.Cancel();

            var game = RocketLeague.RocketLeague.Definition(settings.ReplayFolderOverride);
            var watcher = new ReplayWatch(TimeSpan.FromSeconds(5), _cts.Token);
            watcher.GameRunningChanged += running => Dispatcher.UIThread.Post(() =>
            {
                if (running) _playLog.Begin(DateTime.Now); else _playLog.Stop(DateTime.Now);
                _vm.GameRunning = running;
                if (!running) RepairStatsApi();
                SyncStatsApi();
            });
            // Keeps the open play session's end current and lines like "finished 2 minutes ago" fresh.
            DispatcherTimer.Run(() =>
            {
                if (_vm.GameRunning) _playLog.Touch(DateTime.Now);
                _vm.Refresh();
                return true;
            }, TimeSpan.FromMinutes(1));
            watcher.ReplayAppeared += (_, written) => Dispatcher.UIThread.Post(() => Remind(r => r.FileLanded(written)));
            _statsApi.EventReceived += news => Dispatcher.UIThread.Post(() => OnStatsApiEvent(news));
            _statsApi.StatusChanged += status => Dispatcher.UIThread.Post(() => OnStatsApiStatus(status));
            watcher.ReplaySaved += path => Dispatcher.UIThread.Post(() => _vm.OnReplaySaved(path, _cts.Token));
            // Each folder gets the startup scan of its older replays (see Scan).
            watcher.Started += (g, ct) => { _watched = (g, ct); Scan(); };
            watcher.Watch(game);
            // A replay folder changed in Settings swaps the watcher; same folder keeps it.
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.Settings)) return;
                watcher.Watch(RocketLeague.RocketLeague.Definition(_vm.Settings.ReplayFolderOverride));
                SyncStatsApi();
            };

            _vm.FetchRuntimeIfNeeded(); // signed in to Copilot from before it was a download of its own
            if (!Environment.GetCommandLineArgs().Contains(StartupRegistration.MinimizedArg)) ShowMainWindow();
            SingleInstance.OnStartedAgain(() => Dispatcher.UIThread.Post(ShowMainWindow), _cts.Token);
            _ = _vm.CheckForUpdate(_cts.Token);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Asks the player's Copilot plan with the saved token. A token running low is refreshed first and the new pair saved
    /// (encrypted, like the key); a token GitHub won't refresh reads as signed out.
    /// </summary>
    async Task<string> AskCopilot(string system, string user, Action<string>? soFar, CancellationToken ct)
    {
        CopilotToken token;
        await _refreshing.WaitAsync(ct);
        try
        {
            token = CopilotToken.FromJson(ApiKeyProtector.Unprotect(_vm!.Settings.CopilotTokenProtected)) ?? throw new CoachTakeException(TakeState.BadKey);
            if (token.NeedsRefresh(DateTimeOffset.UtcNow))
            {
                try { token = await _github.RefreshAsync(token.Refresh!, ct); }
                catch (CopilotSignInException) { throw new CoachTakeException(TakeState.BadKey); }
                var saved = ApiKeyProtector.Protect(token.ToJson());
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _vm.Settings = _vm.Settings with { CopilotTokenProtected = saved };
                    _vm.Settings.Save();
                });
            }
        }
        finally { _refreshing.Release(); }
        return await CopilotCoach.AskAsync(token, system, user, ct, soFar: soFar);
    }

    /// <summary>
    /// Asks the player's ChatGPT plan with the saved connection. A token about to run out is refreshed first and the new pair saved
    /// (encrypted, like the key); a connection OpenAI won't refresh reads as signed out. A take at the plan's limit is remembered for
    /// Settings; the next one that goes through clears it.
    /// </summary>
    async Task<string> AskChatGpt(string system, string user, Action<string>? soFar, CancellationToken ct)
    {
        ChatGptToken token;
        await _refreshing.WaitAsync(ct);
        try
        {
            token = await ChatGptCoach.FreshTokenAsync(_vm!.Settings, _chatGpt.RefreshAsync, DateTimeOffset.UtcNow,
                saved => Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _vm.Settings = saved(_vm.Settings);
                    _vm.Settings.Save();
                }).GetTask(), ct);
        }
        finally { _refreshing.Release(); }
        try
        {
            var take = await ChatGptCoach.AskAsync(_http, token.Access, system, user, ct, soFar);
            _gptLimit = false;
            return take;
        }
        catch (CoachTakeException e) when (e.Kind == TakeState.UsedUp) { _gptLimit = true; throw; }
    }

    /// <summary>Settings' "Continue with ChatGPT": the browser sign-in, then one tiny call so a plan that can't be used in apps shows at once.</summary>
    async Task<ChatGptAccount> SignInWithChatGpt(ChatGptSignIn request, CancellationToken ct)
    {
        var (token, email) = await _chatGpt.SignInAsync(request.Previous, request.Email, request.Consent, request.OpenBrowser, ct);
        if (token.PlanUsage) await ChatGptCoach.CheckPlanAsync(_http, token.Access, email, ct);
        return new ChatGptAccount(email, token);
    }

    /// <summary>Reads a replay just saved. When the scan of the older ones got nowhere, each of these gives it one more try.</summary>
    internal async Task<RocketLeague.RocketLeagueMetrics?> AnalyzeAsync(string path, CancellationToken ct)
    {
        try { return await ReadLiveAsync(path, ct); }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                // Posted again: a scan that has only just finished tells how it went first.
                if (_backfill.IsCompleted) Dispatcher.UIThread.Post(ScanIfUnread);
            });
        }
    }

    void ScanIfUnread()
    {
        if (!_vm!.HistoryRead && _vm.Settings.PlayerId is not null && _backfill.IsCompleted) Scan();
    }

    async Task<RocketLeague.RocketLeagueMetrics?> ReadLiveAsync(string path, CancellationToken ct)
    {
        var id = _vm!.Settings.PlayerId;
        if (id is null)
        {
            id = await FindPlayer(path, ct);
            if (id is null) return null;
            var found = id;
            var picked = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_vm.Settings.PlayerId is { } meanwhile) return meanwhile; // picked in Settings while this ran
                _vm.History.SetPlayer(found);
                _vm.Debriefs.SetPlayer(found);
                _vm.SavedGoal.SetPlayer(found);
                _vm.Settings = _vm.Settings with { PlayerId = found, DetectedPlayerId = found };
                _vm.Settings.Save();
                _ = LoadPlayersAsync(); // an open Settings window shows who was found
                return found;
            });
            id = picked;
        }
        return await ReadReplay(path, id, ct);
    }

    /// <summary>
    /// Starts the scan of the watched folder's older replays for the current player. A new scan cancels the previous
    /// one and waits for it, so two scans never write the history at once. History dedupes replays it already knows.
    /// </summary>
    internal void Scan()
    {
        if (_watched is not var (game, folderToken) || _vm is null) return;
        _scan?.Cancel(); // not disposed: the scan still finishing may hold its token
        _scan = CancellationTokenSource.CreateLinkedTokenSource(folderToken);
        var ct = _scan.Token;
        var previous = _backfill;
        var history = _vm.History;
        Dispatcher.UIThread.Post(() => _vm.HistoryRead = false);
        _backfill = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await BackfillAsync(game, history, ct);
        });
    }

    /// <summary>
    /// Reads replays saved before this run (newest first, last 120 days) into the history, so the dashboard
    /// has something to show on first start. Each replay is parsed once; the cache remembers the rest.
    /// </summary>
    async Task BackfillAsync(GameDefinition game, RocketLeague.GameHistory history, CancellationToken ct)
    {
        var (completed, waits) = (false, false);
        try
        {
            var folder = game.ReplayFolder;
            if (!Directory.Exists(folder)) return; // a drive or Documents that is away for now: the next saved replay starts another scan
            if (!CanRead()) { completed = true; return; } // nothing to read is all read
            var files = new DirectoryInfo(folder).GetFiles(game.ReplayFilter)
                .Where(f => f.LastWriteTime > DateTime.Now.AddDays(-120))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            // Games read before the counting changed or "Show me" came, of any age; the ones read below are new and already right.
            Task<bool> Recount(string player)
            {
                Dispatcher.UIThread.Post(() => _vm!.Scan = null); // the new replays are in; this part shows no progress
                return history.RecountAsync(folder, (path, c) => ReadReplay(path, player, c), () => Dispatcher.UIThread.Post(() => { Landed(); _vm!.ShowRecounted(); }), ct,
                    busy: () => _vm!.GameRunning && (waits = true)); // no lag in a match for old numbers
            }
            if (files.Count == 0)
            {
                completed = _vm!.Settings.PlayerId is not { } known || await Recount(known);
                return;
            }
            var unread = files.Count(f => !history.Knows(f.Name));

            var id = _vm!.Settings.PlayerId;
            if (id is null)
            {
                _detecting = true;
                try { id = await FindPlayer(files[0].FullName, ct); }
                finally
                {
                    _detecting = false;
                    var found = id;
                    // Nobody clear (a fixed duo): the open Settings window asks "Which one is you?".
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (found is not null && _vm.Settings.PlayerId is null) // a pick made meanwhile wins
                        {
                            _vm.Settings = _vm.Settings with { PlayerId = found, DetectedPlayerId = found };
                            _vm.Settings.Save();
                        }
                        _ = LoadPlayersAsync();
                    });
                }
                if (id is null || id != _vm.Settings.PlayerId) return;
            }
            ct.ThrowIfCancellationRequested(); // a pick meanwhile cancelled this scan: leave the history to the new one
            history.SetPlayer(id);
            _vm.Debriefs.SetPlayer(id);
            _vm.SavedGoal.SetPlayer(id);

            var (added, gone) = (0, false);
            if (unread > 0) Dispatcher.UIThread.Post(() => _vm.Scan = (0, unread));
            foreach (var f in files.Where(f => !history.Knows(f.Name)))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var played = await ReadReplay(f.FullName, id, ct);
                    ct.ThrowIfCancellationRequested();
                    // a new pick may have moved the history to someone else meanwhile: then these writes are dropped
                    if (played is not null) history.Add(played, f.LastWriteTimeUtc);
                    else history.Skip(f.Name, id);
                }
                catch (Exception e) when (e is not OperationCanceledException) { if (File.Exists(f.FullName)) history.Skip(f.Name, id); else gone = true; }
                var done = ++added;
                Dispatcher.UIThread.Post(() => _vm.Scan = (done, unread));
                if (done % 10 == 0) { history.Save(); Dispatcher.UIThread.Post(Landed); }
            }
            history.Save();
            Dispatcher.UIThread.Post(Landed);
            completed = await Recount(id) && !gone; // when not, the next saved replay starts another scan
        }
        catch (OperationCanceledException) { }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                var last = !ct.IsCancellationRequested; // cancelled since: a newer scan is on its way
                if (last) _vm!.RecountWaits = waits;
                _vm!.EndScan(completed && last);
                _vm.RecountIfClosed(); // it closed again meanwhile
            });
        }
    }

    /// <summary>Games the scan just read: the dashboard, and a session resumed mid-game gets the ones played while the app was closed.</summary>
    void Landed()
    {
        _vm!.Refresh();
        _vm.CatchUp();
    }

    /// <summary>When Rocket League started; <paramref name="unreadable"/> if it runs but its start time cannot be read; null when it is not running.</summary>
    static DateTime? RocketLeagueStartedAt(DateTime unreadable)
    {
        var running = System.Diagnostics.Process.GetProcessesByName("RocketLeague");
        try
        {
            return running.Length == 0 ? null : running.Min(p =>
            {
                try { return p.StartTime; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { return unreadable; }
            });
        }
        finally { foreach (var p in running) p.Dispose(); }
    }

    /// <summary>Connects to the game's live events while it runs and a feature needs them, and stops otherwise.</summary>
    internal void SyncStatsApi()
    {
        var setup = StatsApiSetup(_vm!.Settings);
        if (_vm.GameRunning && setup.Needed(_vm.Settings)) _statsApi.Start(setup.Port);
        else _statsApi.Stop();
        if (!_vm.GameRunning || !_vm.Settings.SaveReminder) _reminder?.Reset();
        ShowStatsApi();
    }

    /// <summary>The game closed: writes the live events' setting again if the game lost it, or puts the old one back if that failed before.</summary>
    internal void RepairStatsApi()
    {
        var now = _vm!.Settings;
        (_, _vm.Settings) = StatsApiSetup(now).Apply(now, now, SaveSettings);
    }

    void ShowMainWindow()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        if (desktop.MainWindow is null)
        {
            var main = new MainWindow { DataContext = _vm };
            Accessibility.ScaleText(main, _textScale);
            main.HiddenToTray += OnHiddenToTray;
            desktop.MainWindow = main;
        }
        desktop.MainWindow.Show();
        if (desktop.MainWindow.WindowState == WindowState.Minimized) desktop.MainWindow.WindowState = WindowState.Normal;
        desktop.MainWindow.Activate();
    }

    /// <summary>The first close hides to the tray with a one-time note in the corner, so nobody thinks it quit or wonders why it's still there.</summary>
    void OnHiddenToTray()
    {
        if (_vm is null || _vm.Settings.TrayHintShown) return;
        _vm.Settings = _vm.Settings with { TrayHintShown = true };
        _vm.Settings.Save();
        TrayHint.Show();
    }

    /// <summary>The main window's way in. No AI yet, or it turned the player down: Settings opens where that is put right.</summary>
    internal void OpenSettings() => ShowSettings(_vm!.NeedsKey || _vm.Latest?.TakeState == TakeState.BadKey || _vm.SummaryState == TakeState.BadKey
        || _vm.Turn?.State == TakeState.BadKey ? SettingsSection.Ai : null);

    /// <summary>"Use an API key": the AI connection with OpenAI picked.</summary>
    internal void OpenSettingsOnKey()
    {
        ShowSettings(SettingsSection.Ai);
        _settingsVm?.GptUseKeyCommand.Execute(null);
    }

    /// <summary>Opens Settings; with a <paramref name="section"/> it opens there ("Set up the coach"), else on the first one, or as it was when already open.</summary>
    void ShowSettings(SettingsSection? section = null)
    {
        if (_vm is null) return;
        if (_settingsWindow is { } open) { open.Activate(); if (section is { } there) open.Show(there); return; }
        // Settings from before PlayerName: take the name from a game already read for this player.
        if (_vm.Settings is { PlayerId: not null, PlayerName: null } && _vm.History.AllGames().MaxBy(g => g.Date)?.Me is { } name)
        {
            _vm.Settings = _vm.Settings with { PlayerName = name };
            _vm.Settings.Save();
        }
        // Save builds on the app's settings of that moment: detection may have found the player since this opened.
        var vm = new SettingsViewModel(_vm.Settings, () => _vm.Settings)
        {
            Updates = _vm,
            PlayReminder = PlayReminder, Log = Log,
            Runtime = _vm.Runtime,
            RequestCode = _github.RequestCodeAsync,
            AwaitApproval = _github.AwaitApprovalAsync,
            CheckPlan = (token, ct) => CopilotCoach.CheckPlanAsync(token, ct),
            SignInWithChatGpt = SignInWithChatGpt,
            GptLimitReached = _gptLimit && _vm.Settings.UseChatGpt,
        };
        _settingsVm = vm;
        _settingsWindow = new SettingsWindow { DataContext = vm };
        Accessibility.ScaleText(_settingsWindow, _textScale);
        vm.Saved += saved => // already on disk, see ApplySettings
        {
            StartupRegistration.Apply(saved.StartWithWindows, _installed);
            if (saved.ChatGptTokenProtected != _vm.Settings.ChatGptTokenProtected) _gptLimit = false; // a new sign-in starts with no limit known
            var newPlayer = saved.PlayerId is { } id && id != _vm.Settings.PlayerId;
            if (newPlayer)
            {
                _scan?.Cancel(); // the old player's scan stops before the history is cleared
                _vm.History.SetPlayer(saved.PlayerId!);
                _vm.Debriefs.SetPlayer(saved.PlayerId!); // takes and summaries were the old player's
                _vm.SavedGoal.SetPlayer(saved.PlayerId!); // so was the goal
            }
            _vm.Settings = saved; // a new folder swaps the watcher, which scans it
            if (newPlayer)
            {
                Scan(); // re-read the replays for the new player
                _ = _vm.OnPlayerChanged(_cts.Token);
            }
            _settingsWindow?.Close();
        };
        vm.Cancelled += () => _settingsWindow?.Close();
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; _settingsVm = null; };
        _ = LoadPlayersAsync();
        _settingsWindow.Show();
        if (section is { } first) _settingsWindow.Show(first);
    }

    /// <summary>Fills the open Settings window's "You" section from the recent replays; again when detection lands.</summary>
    async Task LoadPlayersAsync()
    {
        if (_settingsVm is not { } vm || _vm is null) return;
        var folder = RocketLeague.RocketLeague.Definition(_vm.Settings.ReplayFolderOverride).ReplayFolder;
        if (_candidates is { } cached && cached.Folder == folder) Fill(cached.Players);
        try
        {
            var found = await Task.Run(() => RocketLeague.PlayerIdentity.CandidatesAsync(folder, ct: _cts.Token));
            _candidates = (folder, found);
            Fill(found);
        }
        catch (OperationCanceledException) { }

        void Fill(IReadOnlyList<RocketLeague.PlayerIdentity.Candidate> found)
        {
            var s = _vm.Settings;
            // Detection keeps only the key; remember the name so Settings can show it before any replay is read.
            if (found.FirstOrDefault(c => c.Id == s.PlayerId) is { } me && me.Name != s.PlayerName)
            {
                _vm.Settings = s = s with { PlayerName = me.Name };
                s.Save();
            }
            if (_settingsVm == vm) vm.SetPlayers(found, s.Detected, stillLooking: s.PlayerId is null && _detecting);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

    /// <summary>Windows' "Animation effects" setting (SPI_GETCLIENTAREAANIMATION); on where it cannot be read.</summary>
    static bool WindowsAnimations()
    {
        var on = true;
        return !OperatingSystem.IsWindows() || !SystemParametersInfo(0x1042, 0, ref on, 0) || on;
    }

    void OnTrayClicked(object? sender, EventArgs e) => ShowMainWindow();
    void OnOpenClicked(object? sender, EventArgs e) => ShowMainWindow();
    internal void OnSettingsClicked(object? sender, EventArgs e) => ShowSettings();

    /// <summary>Tray "Check for updates": checks now and opens Settings, whose App section shows the answer.</summary>
    internal void OnCheckUpdatesClicked(object? sender, EventArgs e)
    {
        if (_vm is null) return;
        _ = _vm.CheckNowCommand.ExecuteAsync(null);
        ShowSettings(SettingsSection.App);
    }

    void OnQuitClicked(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }
}
