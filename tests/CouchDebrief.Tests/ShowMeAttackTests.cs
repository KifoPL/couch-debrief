using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using static CouchDebrief.Tests.ConcededTests;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;

namespace CouchDebrief.Tests;

/// <summary>Attempts to make "Show me" do harm: a command in a match, or a change to the game's file nobody agreed to.</summary>
[Collection(HeadlessUi.Name)]
public sealed class ShowMeAttackTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("cd-attack").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);
    static StatsApiEvent E(Kind k, string g, string? file = null) => new(k, g, k == Kind.MatchEnded ? 1 : null, file);

    /// <summary>The app connects on the score screen, after MatchEnded, and the next match starts by itself.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task Connected_on_the_score_screen_nothing_reaches_the_next_match(bool podiumHeard)
    {
        var sent = new List<string>();
        var t = new MatchTracker();
        var opener = new ReplayOpener((c, _) => { sent.Add(c); return Task.FromResult(true); }, t, _ => Task.CompletedTask);
        t.Connected(justStarted: false);
        if (podiumHeard) t.On(E(Kind.PodiumStart, "a"));
        t.On(E(Kind.MatchDestroyed, "b"));
        await opener.OpenAsync("x.replay", 1, "r");
        Assert.Empty(sent);
    }

    /// <summary>A queue pops in the moment between ReplayCreated and the replay's own start.</summary>
    [Fact]
    public async Task A_live_match_between_the_file_and_its_start_gets_no_seek()
    {
        var sent = new List<string>();
        var t = new MatchTracker();
        var never = new TaskCompletionSource();
        var opener = new ReplayOpener((c, _) => { sent.Add(c); return Task.FromResult(true); }, t, _ => never.Task);
        t.Connected(justStarted: true);
        var opening = opener.OpenAsync("x.replay", 1, "r");
        foreach (var n in new[] { E(Kind.ReplayCreated, "", "x"), E(Kind.MatchInitialized, "live") }) { t.On(n); opener.On(n); }
        await opening;
        Assert.Equal(["LoadReplay"], sent);
    }

    MainViewModel Vm(Func<Settings, (StatsApiSetupResult, Settings)> apply, Settings? settings = null, Func<string, int, string?, Task<OpenedReplay>>? open = null)
    {
        var file = Path.Combine(_root, "a.replay");
        File.WriteAllText(file, "");
        var history = GameHistory.InMemory();
        history.Add(Game("1-4", [.. Four.Select((m, i) => m with { StartFrame = 1000 * (i + 1) })], at: GoalFixture.Now.AddMinutes(-7)), DateTime.UtcNow);
        var vm = new MainViewModel(settings ?? new() { AiModel = "x", AiKeyProtected = "x" })
        {
            History = history, Clock = () => GoalFixture.Now, GameStartedAt = () => GoalFixture.Now.AddMinutes(-41), ReplayPath = _ => file,
            ApplySettings = apply, OpenReplay = open ?? ((_, _, _) => Task.FromResult(OpenedReplay.Opened)),
        };
        vm.Refresh();
        vm.GameRunning = true;
        vm.StatsApi = StatsApiStage.Connected;
        return vm;
    }

    /// <summary>"Set it up" turns into "Turn it on": a double click, or a held key, must not answer the question nobody has read.</summary>
    [Theory, InlineData(960, "mouse"), InlineData(720, "mouse"), InlineData(960, "Enter"), InlineData(960, "Space")]
    public Task A_double_click_or_a_held_key_on_set_it_up_only_asks(int width, string how) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var applied = 0;
            var vm = Vm(s => { applied++; return (StatsApiSetupResult.Ok, s); });
            var row = vm.Replays[0].ConcededRows[0];
            vm.Replays[0].ConcededOpen = true;
            vm.ShowConcededCommand.Execute(row);
            var w = new MainWindow { DataContext = vm, Width = width, Height = 680 };
            w.Show();
            w.Activate();
            vm.SeeConcededCommand.Execute(null);
            void Settle() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
            Settle();
            var set = w.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Set it up" && b.IsEffectivelyVisible);
            if (how != "mouse")
            {
                var key = Enum.Parse<PhysicalKey>(how);
                set.Focus(NavigationMethod.Tab);
                for (var i = 0; i < 3; i++) { w.KeyPressQwerty(key, RawInputModifiers.None); Settle(); }
                w.KeyReleaseQwerty(key, RawInputModifiers.None);
                Settle();
            }
            else
            {
                var at = set.TranslatePoint(new(set.Bounds.Width / 2, set.Bounds.Height / 2), w)!.Value;
                for (var i = 0; i < 2; i++) { w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Settle(); }
            }
            var (state, times) = (row.Show, applied);
            if (how != "mouse") // a press of its own is an answer
            {
                w.KeyPressQwerty(Enum.Parse<PhysicalKey>(how), RawInputModifiers.None);
                w.KeyReleaseQwerty(Enum.Parse<PhysicalKey>(how), RawInputModifiers.None);
                Settle();
            }
            w.Close();
            Assert.Equal((ShowMeState.Asking, 0, how == "mouse" ? 0 : 1), (state, times, applied));
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    /// <summary>The whole way with the real file: nothing before the yes, only the rate after it, the same bytes after turning it off.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public Task The_games_file_changes_only_after_the_yes_and_comes_back(bool gameRuns) => ScreenshotTests.Session.Dispatch(() =>
    {
        var ini = Path.Combine(_root, "TAStatsAPI.ini");
        const string Before = "[TAGame.MatchStatsExporter_TA]\r\nPacketSendRate=0\r\nPort=49999\r\n; mine\r\n";
        File.WriteAllText(ini, Before);
        File.SetLastWriteTimeUtc(ini, new(2026, 1, 1));
        CouchDebrief.App.App app = new() { SaveSettings = _ => true, StatsApiSetup = _ => new(ini) };
        var vm = app._vm = Vm(app.ApplySettings);
        vm.GameRunning = gameRuns;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Settings)) app.SyncStatsApi(); }; // as the app wires it
        app.SyncStatsApi();
        var row = vm.Replays[0].ConcededRows[0];
        vm.ShowConcededCommand.Execute(row);
        vm.AnswerShowMeCommand.Execute(row);
        Assert.Equal((ShowMeState.Asking, Before), (row.Show, File.ReadAllText(ini)));
        vm.AnswerShowMeCommand.Execute(row);
        Assert.Equal(Before.Replace("Rate=0", "Rate=1"), File.ReadAllText(ini));
        Assert.Equal(gameRuns ? ShowMeState.NeedsRestart : ShowMeState.GameClosed, row.Show);

        var s = new SettingsViewModel(vm.Settings, () => vm.Settings) { Updates = vm };
        s.ShowMe = false;
        s.Saved += saved => vm.Settings = saved;
        s.SaveCommand.Execute(null);
        Assert.Equal(Before, File.ReadAllText(ini));
        Assert.False(vm.Settings.ShowMe);
        vm.ShowConcededCommand.Execute(row);
        Assert.Equal(ShowMeState.NotSetUp, row.Show);
        app._statsApi.Stop();
    }, CancellationToken.None);

    [Fact]
    public void A_history_file_from_before_has_goals_and_no_links()
    {
        var path = Path.Combine(_root, "history.json");
        var h = GameHistory.Load("1", path);
        h.Add(Game("1-4", [.. Four.Select(m => m with { StartFrame = 7 })]) with { MatchGuid = "0AF1" }, DateTime.UtcNow);
        h.Save();
        Assert.Equal("0AF1", Assert.Single(GameHistory.Load("1", path).AllGames()).MatchGuid);
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        var removed = 0;
        void Strip(JsonNode? n)
        {
            if (n is JsonObject o) { if (o.Remove("StartFrame")) removed++; foreach (var c in o.ToList()) Strip(c.Value); }
            else if (n is JsonArray a) foreach (var c in a) Strip(c);
        }
        Strip(node);
        Assert.Equal(4, removed);
        File.WriteAllText(path, node.ToJsonString());
        var entry = new ReplayEntry("20:30", "x") { Game = Assert.Single(GameHistory.Load("1", path).AllGames()) };
        Assert.Equal(4, entry.ConcededRows.Count);
        Assert.All(entry.ConcededRows, r => Assert.False(r.CanShow));
        Assert.False(entry.CanShowGoals);
    }
}
