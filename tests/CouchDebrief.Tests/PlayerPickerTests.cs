using System.Text.Json;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Who John coaches (issue #6): OnlineID-0 players, the "That's not me" list, and Save keeping a detected player.</summary>
public class PlayerPickerTests
{
    const string Steam = "76561198000000002";
    const string EpicId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
    const string Kestrel = "epic:" + EpicId;

    static readonly PlayerIdentity.Candidate KestrelC = new(Kestrel, "Kestrel", "Epic", 14, 15);
    static readonly PlayerIdentity.Candidate Nightowl = new(Steam, "nightowl_rl", "Steam", 15, 15);
    static readonly PlayerIdentity.Candidate Marrow = new("76561198000000003", "Marrow", "Steam", 3, 15);
    static readonly PlayerIdentity.Candidate[] Wrong = [Nightowl, KestrelC, Marrow];

    static JsonElement Stat(string name, string onlineId) => JsonSerializer.SerializeToElement(new { Name = name, OnlineID = onlineId });

    // ---- bug 1: OnlineID 0 players were never candidates ----

    /// <summary>Regression: an Epic player (OnlineID 0) next to a Steam duo partner; the only candidate used to be the partner.</summary>
    [Fact]
    public void An_epic_player_is_a_detection_candidate()
    {
        var replay = new FakeReplay().Player(1, "Kestrel", 0, onlineId: "0").Player(2, "nightowl_rl", 0, onlineId: Steam)
            .Epic(1, EpicId).Frame(0).Build();

        var players = PlayerIdentity.Players(replay).ToList();

        Assert.Contains((Kestrel, "Kestrel", ""), players);
        Assert.Contains((Steam, "nightowl_rl", ""), players);
    }

    [Fact]
    public void Key_is_the_online_id_then_the_epic_id_then_the_name()
    {
        Assert.Equal(Steam, PlayerIdentity.Key(Stat("nightowl_rl", Steam)));
        Assert.Equal(Kestrel, PlayerIdentity.Key(Stat("Kestrel", "0"), new Dictionary<string, string> { ["Kestrel"] = EpicId }));
        Assert.Equal("name:Kestrel", PlayerIdentity.Key(Stat("Kestrel", "0")));
        Assert.Null(PlayerIdentity.Key(Stat("", "0")));
    }

    [Fact]
    public void Bots_are_not_candidates_and_the_platform_is_named()
    {
        var replay = JsonSerializer.SerializeToElement(new
        {
            properties = new
            {
                PlayerStats = new object[]
                {
                    new { Name = "Kestrel", OnlineID = "0", Platform = new { kind = "OnlinePlatform", value = "OnlinePlatform_Epic" } },
                    new { Name = "SoftThunder27", OnlineID = "2535400000000001", Platform = new { kind = "OnlinePlatform", value = "OnlinePlatform_Dingo" } },
                    new { Name = "Sundown", OnlineID = "0", bBot = true },
                },
            },
            objects = Array.Empty<string>(),
        });

        Assert.Equal([("name:Kestrel", "Kestrel", "Epic"), ("2535400000000001", "SoftThunder27", "Xbox")], PlayerIdentity.Players(replay));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_epic_player_gets_analysed(bool epicIdInReplay)
    {
        var fake = new FakeReplay().Player(1, "Kestrel", 0, onlineId: "0").Player(2, "nightowl_rl", 0, onlineId: Steam);
        if (epicIdInReplay) fake.Epic(1, EpicId);
        var replay = fake.Ball(0, 0).Car(1, 0, -1000).Car(2, 0, -2000).Frame(0, delta: 0).Frame(0.1).Build();

        var metrics = ReplayAnalyzer.Analyze(replay, "fake.replay", epicIdInReplay ? Kestrel : "name:Kestrel");

        Assert.NotNull(metrics);
        Assert.Equal("Kestrel", metrics.Me);
        Assert.Null(ReplayAnalyzer.Analyze(replay, "fake.replay", "epic:someone-else"));
    }

    [Fact]
    public void The_list_is_regulars_most_often_first_at_most_six()
    {
        var regulars = Enumerable.Range(1, 8).Select(i => new PlayerIdentity.Candidate($"id{i}", $"p{i}", "Steam", i + 1, 15)).ToList();
        var ranked = PlayerIdentity.Rank([new("once", "one-off", "Epic", 1, 15), .. regulars]);
        Assert.Equal(["p8", "p7", "p6", "p5", "p4", "p3"], ranked.Select(c => c.Name));

        // nobody seen twice (a first replay): everyone counts
        Assert.Equal(["one-off"], PlayerIdentity.Rank([new("once", "one-off", "Epic", 1, 1)]).Select(c => c.Name));
    }

    // ---- bug 2: Save wrote back the PlayerId of the moment Settings opened ----

    /// <summary>Regression: Settings opens before detection, detection lands, Save after an unrelated change; PlayerId came back null.</summary>
    [Fact]
    public void Settings_opened_before_detection_keep_the_detected_player()
    {
        var main = new Settings();                              // first start: nobody detected yet
        var settings = new SettingsViewModel(main, () => main); // App.ShowSettings: the user opens Settings right away
        main = main with { PlayerId = Steam, PlayerName = "nightowl_rl" }; // detection lands, saved to disk
        settings.Coach = CoachId.Tm8;                            // the user changes something unrelated
        settings.Saved += s => main = s;                        // App: _vm.Settings = saved
        settings.SaveCommand.Execute(null);

        Assert.Equal((Steam, "nightowl_rl", false), (main.PlayerId, main.PlayerName, main.PlayerPicked));
        Assert.Equal(CoachId.Tm8, main.Coach);
    }

    // ---- the "You" section ----

    static SettingsViewModel Open(Settings s, out Func<Settings?> save)
    {
        var vm = new SettingsViewModel(s, () => s);
        Settings? last = null;
        vm.Saved += x => last = x;
        save = () => { vm.SaveCommand.Execute(null); return last; };
        return vm;
    }

    [Fact]
    public void Detection_landing_while_open_updates_the_row_in_place()
    {
        var vm = new SettingsViewModel(new Settings());
        vm.SetPlayers([], null, stillLooking: true);
        Assert.True(vm.IsLooking);
        Assert.False(vm.ShowPlayerRow);

        vm.SetPlayers([KestrelC, Nightowl], Kestrel);

        Assert.Equal(PlayerLookup.Found, vm.Lookup);
        Assert.True(vm.ShowPlayerRow);
        Assert.Equal("Kestrel", vm.PlayerName);
        Assert.Equal("Epic · in 14 of 15 recent replays", vm.PlayerLine);
        Assert.True(vm.Players.Single(p => p.Name == "Kestrel").IsDetected);
    }

    [Fact]
    public void Detection_landing_closes_the_list_it_opened_itself()
    {
        var vm = new SettingsViewModel(new Settings());
        vm.SetPlayers([KestrelC, Nightowl], null); // not sure yet: the list asks
        Assert.True(vm.PickerOpen);

        vm.SetPlayers([KestrelC, Nightowl], Kestrel);

        Assert.False(vm.PickerOpen);
        Assert.True(vm.ShowPlayerRow);
    }

    [Fact]
    public void Not_me_then_a_pick_saves_it_and_detection_never_overrides_it()
    {
        var vm = Open(new Settings { PlayerId = Steam, PlayerName = "nightowl_rl" }, out var save);
        vm.SetPlayers(Wrong, Steam);
        Assert.Equal("nightowl_rl", vm.PlayerName);

        vm.NotMeCommand.Execute(null);
        Assert.True(vm.PickerOpen);
        Assert.False(vm.ShowPlayerRow);
        vm.SetPlayers(Wrong, Steam); // the list refreshes while open: it stays open
        Assert.True(vm.PickerOpen);
        vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));

        Assert.False(vm.PickerOpen);
        Assert.True(vm.PickedByHand);
        Assert.Equal("Picked by you · Epic · in 14 of 15 recent replays", vm.PlayerLine);
        var saved = save()!;
        Assert.Equal((Kestrel, "Kestrel", true), (saved.PlayerId, saved.PlayerName, saved.PlayerPicked));

        var again = new SettingsViewModel(saved);
        Assert.Equal("Kestrel", again.PlayerName); // before any replay is read
        again.SetPlayers(Wrong, Steam);            // detection still thinks it is the partner
        Assert.Equal("Kestrel", again.PlayerName);
        Assert.True(again.PickedByHand);
    }

    [Fact]
    public void A_pick_in_the_window_survives_detection_landing()
    {
        var vm = new SettingsViewModel(new Settings());
        vm.SetPlayers([KestrelC, Nightowl], null); // no clear winner yet
        vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));

        vm.SetPlayers([KestrelC, Nightowl], Steam);

        Assert.Equal("Kestrel", vm.PlayerName);
    }

    [Fact]
    public void Picking_the_found_one_goes_back_to_automatic()
    {
        var vm = Open(new Settings { PlayerId = Kestrel, PlayerName = "Kestrel", PlayerPicked = true }, out var save);
        vm.SetPlayers(Wrong, Steam);
        vm.NotMeCommand.Execute(null);

        vm.ChooseCommand.Execute(vm.Players.Single(p => p.IsDetected));

        Assert.False(vm.PickedByHand);
        var saved = save()!;
        Assert.Equal((Steam, false), (saved.PlayerId, saved.PlayerPicked));
    }

    /// <summary>Regression: after a pick was saved, reopening lost who detection found, so there was no way back to automatic.</summary>
    [Fact]
    public void After_a_saved_pick_the_detected_player_is_still_tagged()
    {
        var vm = Open(new Settings { PlayerId = Steam, DetectedPlayerId = Steam, PlayerName = "nightowl_rl" }, out var save);
        vm.SetPlayers(Wrong, Steam);
        vm.NotMeCommand.Execute(null);
        vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));
        var picked = save()!;
        Assert.Equal((Kestrel, true, Steam), (picked.PlayerId, picked.PlayerPicked, picked.Detected));

        var again = Open(picked, out var saveAgain);
        again.SetPlayers(Wrong, picked.Detected); // App.LoadPlayersAsync, no fresh detection
        Assert.Equal("nightowl_rl", again.Players.Single(p => p.IsDetected).Name);
        again.NotMeCommand.Execute(null);
        again.ChooseCommand.Execute(again.Players.Single(p => p.IsDetected));

        var automatic = saveAgain()!;
        Assert.Equal((Steam, false), (automatic.PlayerId, automatic.PlayerPicked));
    }

    [Fact]
    public void A_pick_over_a_player_detected_before_this_change_remembers_them()
    {
        // settings.json from before DetectedPlayerId: the coached player was the detected one
        var vm = Open(new Settings { PlayerId = Steam, PlayerName = "nightowl_rl" }, out var save);
        vm.SetPlayers(Wrong, Steam);
        vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));

        Assert.Equal(Steam, save()!.Detected);
    }

    [Fact]
    public void No_clear_winner_asks_with_the_list_open_and_esc_cannot_close_it()
    {
        var vm = new SettingsViewModel(new Settings());
        vm.SetPlayers([new(Kestrel, "Kestrel", "Epic", 12, 12), new(Steam, "nightowl_rl", "Steam", 12, 12)], null);

        Assert.Equal(PlayerLookup.Unsure, vm.Lookup);
        Assert.True(vm.PickerOpen);
        vm.ClosePickerCommand.Execute(null);
        Assert.True(vm.PickerOpen); // nobody to fall back to: the list is the question
        Assert.Equal("Epic · in all 12 recent replays", vm.Players[0].Line);
    }

    [Fact]
    public void Esc_closes_the_list_without_a_change()
    {
        var vm = Open(new Settings { PlayerId = Steam, PlayerName = "nightowl_rl" }, out var save);
        vm.SetPlayers(Wrong, Steam);
        vm.NotMeCommand.Execute(null);

        vm.ClosePickerCommand.Execute(null);

        Assert.False(vm.PickerOpen);
        Assert.True(vm.ShowPlayerRow);
        var saved = save()!;
        Assert.Equal((Steam, false), (saved.PlayerId, saved.PlayerPicked));
    }

    [Fact]
    public void No_replays_says_so_with_the_coach_name()
    {
        var vm = new SettingsViewModel(new Settings { CoachFirstName = "Agnes" });
        vm.SetPlayers([], null);

        Assert.True(vm.IsNoReplays);
        Assert.False(vm.PickerOpen);
        Assert.Equal("Save a replay in Rocket League and Agnes finds you in it.", vm.NoReplaysLine);
        Assert.Equal("Agnes is looking for you in your replays…", vm.LookingLine);
    }

    [Fact]
    public void A_known_player_stays_shown_when_no_replays_are_left()
    {
        var vm = new SettingsViewModel(new Settings { PlayerId = Steam, PlayerName = "nightowl_rl" });
        vm.SetPlayers([], null);

        Assert.True(vm.ShowPlayerRow);
        Assert.Equal("nightowl_rl", vm.PlayerName);
    }

    /// <summary>Settings saved before this change have a PlayerId but no PlayerName; the row must never show an empty name.</summary>
    [Fact]
    public void A_player_detected_before_this_change_never_shows_an_empty_name()
    {
        var vm = new SettingsViewModel(new Settings { PlayerId = Steam });
        vm.SetPlayers([], null);

        Assert.False(vm.ShowPlayerRow && vm.PlayerName.Length == 0, "the \"You\" row shows a blank name");
    }

    [Fact]
    public void A_player_without_a_saved_name_is_looked_up_not_shown_blank()
    {
        var vm = new SettingsViewModel(new Settings { PlayerId = Steam });
        Assert.True(vm.IsLooking); // until the replays name them
        Assert.False(vm.ShowPlayerRow);

        vm.SetPlayers(Wrong, Steam);

        Assert.Equal("nightowl_rl", vm.PlayerName);
        Assert.True(vm.ShowPlayerRow);
    }

    [Fact]
    public void A_saved_player_with_no_name_outside_the_recent_replays_stays_the_player()
    {
        var vm = Open(new Settings { PlayerId = "76561198000000001" }, out var save);
        vm.SetPlayers(Wrong, null); // not among them, no clear winner either

        Assert.Equal(PlayerLookup.Found, vm.Lookup);
        Assert.False(vm.PickerOpen); // not "Which one is you?": someone is saved
        Assert.True(vm.ShowPlayerRow);
        Assert.Equal(("Your saved player", "Not in your recent replays"), (vm.PlayerName, vm.PlayerLine));
        Assert.True(vm.NotMeCommand.CanExecute(null));
        Assert.Equal("76561198000000001", save()!.PlayerId);
    }

    /// <summary>Regression: a pick saved while a new replay was read let the old player's game into the new history.</summary>
    [Fact]
    public async Task A_replay_read_for_the_previous_player_stays_out_of_the_new_history()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var gate = new TaskCompletionSource<RocketLeagueMetrics?>();
        var vm = new MainViewModel(new Settings()) { History = history, Analyze = (_, _) => gate.Task };

        var saving = vm.OnReplaySaved("live.replay");
        history.SetPlayer("new"); // the pick lands mid-analysis
        gate.SetResult(DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true) with { PlayerId = "old" });
        await saving;

        Assert.Empty(history.Games());
        Assert.Equal("Couldn't find you in this replay.", vm.Replays[0].Details);
    }

    /// <summary>The second read, for the player picked meanwhile, is the game that lands.</summary>
    [Fact]
    public async Task A_replay_read_across_a_pick_is_read_again_for_the_new_player()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var gate = new TaskCompletionSource<RocketLeagueMetrics?>();
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var reads = 0;
        var vm = new MainViewModel(new Settings())
        {
            History = history,
            Analyze = (_, _) => ++reads == 1 ? gate.Task : Task.FromResult<RocketLeagueMetrics?>(game with { PlayerId = "new" }),
        };

        var saving = vm.OnReplaySaved("live.replay");
        history.SetPlayer("new");
        await vm.OnPlayerChanged(); // App, on a saved pick
        gate.SetResult(game with { PlayerId = "old" });
        await saving;

        Assert.Equal(2, reads);
        Assert.Equal("new", Assert.Single(history.Games()).PlayerId);
        Assert.Equal("new", vm.Replays[0].Game!.PlayerId);
    }

    /// <summary>
    /// A game read for the previous player before the pick stays in tonight's feed, so the session summary counts it
    /// against the new player's history.
    /// </summary>
    [Fact]
    public async Task A_pick_keeps_the_previous_players_games_out_of_the_session_summary()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var vm = new MainViewModel(new Settings())
        {
            History = history, GameStartedAt = () => new(2026, 12, 17, 19, 50, 0), GameRunning = true, Debriefs = new InMemoryDebriefStore(),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game with { PlayerId = "old" }),
        };
        await vm.OnReplaySaved("live.replay");

        history.SetPlayer("new"); // what App does on a pick saved in Settings
        await vm.OnPlayerChanged(); // App, on a saved pick
        vm.GameRunning = false; // the game closes: tonight is summed up

        Assert.True(vm.Summary is null || vm.Summary.Games == 0, $"summary counts {vm.Summary?.Games} game(s) read for the previous player");
    }

    [Fact]
    public async Task A_pick_reads_tonights_replays_again_for_the_new_player()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var vm = new MainViewModel(new Settings())
        {
            History = history,
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game with { PlayerId = history.PlayerId }), // read for whoever is current
        };
        await vm.OnReplaySaved("live.replay");

        history.SetPlayer("new"); // App, on a saved pick
        await vm.OnPlayerChanged();

        Assert.Equal("new", vm.Replays[0].Game!.PlayerId);
        Assert.Equal("new", Assert.Single(history.Games()).PlayerId);
    }

    [Fact]
    public async Task A_read_that_finds_nobody_across_a_pick_is_read_again()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var gate = new TaskCompletionSource<RocketLeagueMetrics?>();
        var reads = 0;
        var vm = new MainViewModel(new Settings())
        {
            History = history,
            Analyze = (_, _) => ++reads == 1 ? gate.Task
                : Task.FromResult<RocketLeagueMetrics?>(DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true) with { PlayerId = "new" }),
        };

        var saving = vm.OnReplaySaved("live.replay");
        history.SetPlayer("new");
        await vm.OnPlayerChanged(); // App, on a saved pick
        gate.SetResult(null); // the old player was not in this replay
        await saving;

        Assert.Equal("new", vm.Replays[0].Game?.PlayerId);
    }

    [Fact]
    public void Not_me_waits_for_the_players_from_the_replays()
    {
        var vm = new SettingsViewModel(new Settings { PlayerId = Steam, PlayerName = "nightowl_rl" });
        Assert.True(vm.ShowPlayerRow);
        Assert.False(vm.NotMeCommand.CanExecute(null)); // the list would be empty

        vm.SetPlayers(Wrong, Steam);

        Assert.True(vm.NotMeCommand.CanExecute(null));
    }

    /// <summary>Regression: the old player's scan could still write a game or a skip after a new pick cleared the history.</summary>
    [Fact]
    public void A_scan_for_the_previous_player_cannot_write_into_the_new_history()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer(Steam);
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true) with { PlayerId = Steam };
        history.SetPlayer(Kestrel); // the pick, while the old scan is mid-replay

        history.Add(game, DateTime.UtcNow);
        history.Skip("old.replay", Steam);

        Assert.Empty(history.Games());
        Assert.False(history.Knows(game.File)); // the new scan still reads both for the new player
        Assert.False(history.Knows("old.replay"));
        history.Add(game with { PlayerId = Kestrel }, DateTime.UtcNow);
        Assert.Single(history.Games());
    }

    /// <summary>Regression: tonight's summary, already up when the game closed, kept the previous player's record after a pick.</summary>
    [Fact]
    public async Task A_pick_after_the_game_closed_does_not_keep_the_previous_players_summary()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var vm = new MainViewModel(new Settings())
        {
            History = history, GameStartedAt = () => new(2026, 12, 17, 19, 50, 0), GameRunning = true, Debriefs = new InMemoryDebriefStore(),
            // the old player won this one; the new player is not in it
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(history.PlayerId == "old" ? game with { PlayerId = "old" } : null),
        };
        await vm.OnReplaySaved("live.replay");
        vm.GameRunning = false; // the game closes: tonight is summed up
        Assert.Equal(1, vm.Summary?.Games);

        history.SetPlayer("new"); // App, on a saved pick
        await vm.OnPlayerChanged();

        Assert.True(vm.Summary is null || vm.Summary.Games == 0,
            $"summary still shows the previous player's night: {vm.SummaryRecord} (dots: {vm.SummaryDots.Count})");
    }

    /// <summary>Regression: a take still being written for the previous player's game landed after the pick, in John's bubble.</summary>
    [Fact]
    public async Task A_take_for_the_previous_players_game_does_not_land_after_a_pick()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var take = new TaskCompletionSource<string>();
        var vm = new MainViewModel(new Settings { AiModel = "some/model", AiKeyProtected = "x" })
        {
            History = history, Debriefs = new InMemoryDebriefStore(),
            Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(history.PlayerId == "old" ? game with { PlayerId = "old" } : null),
            AskCoach = (_, _, ct) => take.Task.WaitAsync(ct),
        };
        var saving = vm.OnReplaySaved("live.replay");
        while (vm.Latest!.TakeState != TakeState.Pending) await Task.Delay(10); // John is writing the old player's take

        history.SetPlayer("new");
        await vm.OnPlayerChanged();
        take.SetResult("Nice demo on the old player's win.");
        await saving;

        Assert.Null(vm.Latest!.Game);
        Assert.NotEqual(TakeState.Ready, vm.Latest.TakeState);
        Assert.DoesNotContain(vm.Talk, t => t.Text.Contains("old player's"));
    }

    /// <summary>Regression: a second pick during the re-read for the first one left tonight's replay as "Couldn't find you", never read for the latest player.</summary>
    [Fact]
    public async Task A_second_pick_during_the_re_read_still_reads_the_replay_for_the_latest_player()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("a");
        var game = DashboardFixture.Game(new DateTime(2026, 12, 17, 20, 0, 0), win: true);
        var first = new TaskCompletionSource<RocketLeagueMetrics?>();
        var second = new TaskCompletionSource<RocketLeagueMetrics?>();
        var reads = 0;
        var vm = new MainViewModel(new Settings())
        {
            History = history,
            Analyze = (_, _) => ++reads switch
            {
                1 => first.Task,
                2 => second.Task,
                _ => Task.FromResult<RocketLeagueMetrics?>(game with { PlayerId = history.PlayerId }),
            },
        };

        var saving = vm.OnReplaySaved("live.replay");
        history.SetPlayer("b");
        await vm.OnPlayerChanged();
        first.SetResult(game with { PlayerId = "a" });
        while (reads < 2) await Task.Delay(10); // re-reading for "b"
        history.SetPlayer("c");
        await vm.OnPlayerChanged();
        second.SetResult(game with { PlayerId = "b" });
        await saving;

        Assert.Equal("c", vm.Replays[0].Game?.PlayerId);
    }

    [Fact]
    public async Task A_pick_asks_john_again_only_about_the_newest_game()
    {
        var history = GameHistory.InMemory();
        history.SetPlayer("old");
        int asked = 0, running = 0, most = 0;
        var vm = new MainViewModel(new Settings { AiModel = "some/model", AiKeyProtected = "x" })
        {
            History = history,
            Analyze = (path, _) => Task.FromResult<RocketLeagueMetrics?>(
                DashboardFixture.Game(new DateTime(2026, 12, 17, 20, int.Parse(path), 0), win: true) with { PlayerId = history.PlayerId }),
            AskCoach = async (_, _, _) =>
            {
                asked++;
                most = Math.Max(most, ++running);
                await Task.Yield();
                running--;
                return "A take.";
            },
        };
        foreach (var path in new[] { "1", "2", "3" }) await vm.OnReplaySaved(path);
        Assert.Equal(3, asked); // one take per game as each was saved

        asked = most = 0;
        history.SetPlayer("new");
        await vm.OnPlayerChanged();
        for (var i = 0; i < 200 && vm.Latest?.TakeState != TakeState.Ready; i++) await Task.Delay(10);
        await Task.Delay(100); // room for any other take to start

        Assert.Equal(1, asked);
        Assert.Equal(1, most);
        Assert.Equal(TakeState.Ready, vm.Latest!.TakeState);
        Assert.Equal("3", vm.Latest.Path);
    }

    [Fact]
    public void Cancel_changes_nothing()
    {
        var vm = new SettingsViewModel(new Settings { PlayerId = Steam });
        vm.SetPlayers(Wrong, Steam);
        var saved = false;
        vm.Saved += _ => saved = true;
        vm.ChooseCommand.Execute(vm.Players.Single(p => p.Name == "Kestrel"));

        vm.CancelCommand.Execute(null);

        Assert.False(saved);
    }

    [Fact]
    public void Player_fields_round_trip_in_settings_json()
    {
        var path = Path.Combine(Path.GetTempPath(), $"couch-debrief-player-{Guid.NewGuid():N}.json");
        try
        {
            new Settings { PlayerId = Kestrel, PlayerName = "Kestrel", PlayerPicked = true }.Save(path);
            var s = Settings.Load(path);
            Assert.Equal((Kestrel, "Kestrel", true), (s.PlayerId, s.PlayerName, s.PlayerPicked));
        }
        finally { File.Delete(path); }
    }
}
