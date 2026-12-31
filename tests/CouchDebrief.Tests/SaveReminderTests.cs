using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;
using Result = CouchDebrief.RocketLeague.StatsApiSetupResult;

namespace CouchDebrief.Tests;

/// <summary>When the coach asks for the replay, on a fake stream of match events and with a clock the test turns.</summary>
[Collection(HeadlessUi.Name)] // the app wiring opens the real window
public sealed class SaveReminderTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("cd-reminder").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    readonly List<(Action Act, TimeSpan Wait)> _waits = [];
    DateTime _now = new(2026, 12, 17, 20, 0, 0, DateTimeKind.Utc);
    void After(Action act, TimeSpan wait) => _waits.Add((act, wait));
    /// <summary>The waits of this length are over. Returns how many there were.</summary>
    int Pass(TimeSpan wait)
    {
        var over = _waits.Where(w => w.Wait == wait).ToList();
        _waits.RemoveAll(w => w.Wait == wait);
        foreach (var w in over) w.Act();
        return over.Count;
    }

    static StatsApiEvent Start(string match = "m1") => new(Kind.MatchCreated, match);
    static StatsApiEvent End(string match = "m1", int winner = 1) => new(Kind.MatchEnded, match, winner);
    static StatsApiEvent Leave(string match = "m1") => new(Kind.MatchDestroyed, match);
    /// <summary>The game writes this when a saved replay opens. It names no match; the two start events of that old match follow.</summary>
    static StatsApiEvent Opened => new(Kind.ReplayCreated, "", FileName: "a");
    static StatsApiEvent[] Watch(string match = "m1") => [Opened, new(Kind.MatchInitialized, match), Start(match)];
    /// <summary>Every jump inside a replay.</summary>
    static StatsApiEvent[] Seek(string match = "m1") => [Leave(match), Start(match)];

    /// <summary>A reminder that heard these events, each with two seconds after it.</summary>
    SaveReminder Heard(params StatsApiEvent[] news)
    {
        var r = new SaveReminder(After, new(() => _now - DateTime.MinValue), () => _now);
        foreach (var n in news) { r.On(n); Pass(SaveReminder.Grace); }
        return r;
    }

    // ---- The rules ----

    [Fact]
    public void It_shows_two_seconds_after_the_end_and_not_before()
    {
        var r = new SaveReminder(After, new(() => _now - DateTime.MinValue), () => _now);
        r.On(Start());
        r.On(new(Kind.MatchInitialized, "m1")); // the second start event of the same match
        r.On(End());
        r.On(new(Kind.PodiumStart, "m1"));
        Assert.Equal(ReminderShows.Nothing, r.Shows);
        Assert.Equal(1, Pass(TimeSpan.FromSeconds(2)));
        Assert.Equal(ReminderShows.SaveIt, r.Shows);

        r.On(Start("m2"));
        r.On(End("m2"));
        r.On(Leave("m2")); // gone within the two seconds
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.Nothing, r.Shows);
    }

    [Fact]
    public void A_file_before_the_end_or_in_the_two_seconds_keeps_it_quiet()
    {
        var r = new SaveReminder(After, new(() => _now - DateTime.MinValue), () => _now);
        r.On(Start());
        r.FileLanded(_now);
        r.On(End());
        Assert.Equal(0, Pass(SaveReminder.Grace));

        r.On(Start("m2"));
        r.On(End("m2"));
        r.FileLanded(_now);
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.Nothing, r.Shows);
    }

    [Fact]
    public void A_file_turns_it_into_got_it_for_a_moment_and_leaving_takes_it_away_at_once()
    {
        var r = Heard(Start(), End());
        r.FileLanded(_now);
        Assert.Equal(ReminderShows.GotIt, r.Shows);
        Pass(TimeSpan.FromSeconds(1.5));
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        r = Heard(Start(), End());
        r.On(Leave());
        Assert.Equal(ReminderShows.Nothing, r.Shows);
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows); // he already asked once
    }

    [Fact] public void Quiet_offline() => Quiet(Start(""), End(""));
    [Fact] public void Quiet_without_a_winner() => Quiet(Start(), End(winner: -1));
    [Fact] public void Quiet_in_a_watched_replay() => Quiet([.. Watch(), End()]);
    [Fact] public void Quiet_in_a_watched_replay_after_jumps() => Quiet([.. Watch(), .. Seek(), .. Seek(), End()]);
    [Fact] public void Quiet_in_a_second_replay_opened_from_the_first() => Quiet([.. Watch("m0"), .. Seek("m0"), Leave("m0"), .. Watch(), .. Seek(), End()]);
    [Fact] public void Quiet_in_the_same_replay_opened_again() => Quiet([.. Watch(), Leave(), .. Watch(), End()]);
    [Fact] public void Quiet_when_the_start_was_not_seen() => Quiet(End());
    [Fact] public void Quiet_when_the_player_left_before_the_end() => Quiet(Start(), Leave(), End());

    void Quiet(params StatsApiEvent[] news)
    {
        var r = Heard(news);
        Assert.Equal(ReminderShows.Nothing, r.Shows);
        r.On(Leave());
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        // The next real match is not affected.
        r.On(Start("next"));
        r.On(End("next"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
    }

    [Fact]
    public void A_lost_connection_takes_it_away_and_forgets_the_match()
    {
        var r = Heard(Start(), End());
        r.Reset();
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        r = Heard(Start());
        r.Reset();
        r.On(End());
        Assert.Equal(0, Pass(SaveReminder.Grace));
    }

    [Fact]
    public void A_match_joined_again_counts_and_keeps_its_file()
    {
        Assert.Equal(ReminderShows.SaveIt, Heard(Start(), Leave(), Start(), End()).Shows);
        var r = Heard(Start());
        r.FileLanded(_now);
        r.On(Leave());
        r.On(Start());
        r.On(End());
        Assert.Equal(0, Pass(SaveReminder.Grace));
    }

    /// <summary>The file and the event take different ways here, so either can be first.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)] // the file second: A_file_saved_before_the_next_match_starts_by_itself_counts_for_the_old_one
    public void Saving_and_leaving_at_once_does_not_silence_the_next_match(bool fileFirst, bool nextByItself)
    {
        var r = Heard(Start(), End());
        if (fileFirst) r.FileLanded(_now);
        var next = nextByItself ? NextByItself : [Leave(), Start("m2"), new(Kind.MatchInitialized, "m2")];
        r.On(next[0]);
        if (!fileFirst) r.FileLanded(_now);
        r.On(next[1]);
        r.On(next[2]);
        Pass(SaveReminder.GotItFor);
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        r.On(End("m2"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
    }

    [Fact]
    public void A_file_soon_after_leaving_belongs_to_that_match_even_in_the_next_one()
    {
        var r = Heard(Start("a"), End("a"), Leave("a"));
        r.On(Start("b"));
        r.FileLanded(_now);
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        // Match b has no file of its own yet.
        r.On(End("b"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);

        // After the ten seconds a file is b's.
        r.FileLanded(_now);
        Assert.Equal(ReminderShows.GotIt, r.Shows);
    }

    [Fact]
    public void A_match_joined_again_takes_its_late_file()
    {
        var r = Heard(Start(), Leave(), Start());
        r.FileLanded(_now);
        r.On(End());
        Assert.Equal(0, Pass(SaveReminder.Grace));
    }

    /// <summary>A replay the player renamed, or an old one a sync tool put back, is new to the folder but was written earlier.</summary>
    [Fact]
    public void Only_a_file_written_since_the_start_of_the_match_counts()
    {
        var started = _now;
        var r = Heard(Start());
        _now = started.AddMinutes(6);
        r.On(End());
        r.FileLanded(started.AddSeconds(-2.1));
        Assert.Equal(1, Pass(SaveReminder.Grace));
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        r.FileLanded(started.AddDays(-3));
        Assert.Equal(ReminderShows.SaveIt, r.Shows);

        r = Heard(Start("m2"), End("m2"));
        r.FileLanded(_now.AddSeconds(-2)); // file times are coarse
        Assert.Equal(ReminderShows.GotIt, r.Shows);
    }

    /// <summary>What the real game sends when the next private match starts by itself (2026-12-29).</summary>
    static readonly StatsApiEvent[] NextByItself = [Leave("m2"), Start(""), new(Kind.MatchInitialized, "m2")];

    [Fact]
    public void The_next_match_starting_by_itself_takes_it_away_at_the_first_event()
    {
        var r = Heard(Start(), End());
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        foreach (var n in NextByItself)
        {
            r.On(n);
            Assert.Equal(ReminderShows.Nothing, r.Shows);
        }
        Pass(SaveReminder.AfterLeaving);
        r.On(End("m2"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        r.FileLanded(_now);
        Assert.Equal(ReminderShows.GotIt, r.Shows);
    }

    [Fact]
    public void Another_matchs_end_during_play_changes_nothing()
    {
        var r = Heard(Start(), Leave("other"));
        Assert.Equal(0, Pass(SaveReminder.AfterLeaving)); // not left
        r.On(End());
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        r.FileLanded(_now);
        Assert.Equal(ReminderShows.GotIt, r.Shows);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)] // saved at the last moment: the file is noticed only after this many events of the next match
    [InlineData(2)]
    [InlineData(3)]
    public void A_file_saved_before_the_next_match_starts_by_itself_counts_for_the_old_one(int noticedAfter)
    {
        var r = Heard(Start(), End());
        var saved = _now;
        if (noticedAfter == 0)
        {
            r.FileLanded(saved);
            Assert.Equal(ReminderShows.GotIt, r.Shows);
            Pass(SaveReminder.GotItFor);
            _now = _now.AddSeconds(15);
        }
        for (var i = 0; i < NextByItself.Length; i++)
        {
            r.On(NextByItself[i]);
            if (i + 1 == noticedAfter) r.FileLanded(saved);
        }
        Pass(SaveReminder.AfterLeaving);
        r.On(End("m2"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows); // m2 has no file of its own
    }

    /// <summary>Straight from the replay, or after leaving it.</summary>
    [Fact]
    public void A_live_match_after_a_watched_replay_is_reminded()
    {
        Assert.Equal(ReminderShows.SaveIt, Heard([.. Watch("old"), .. Seek("old"), End("old"), Start("live"), End("live")]).Shows);
        Assert.Equal(ReminderShows.SaveIt, Heard([.. Watch("old"), .. Seek("old"), End("old"), Leave("old"), Start("live"), End("live")]).Shows);
    }

    /// <summary>The match on the score screen has ended, so any guid ends it, also the replay's. The replay and the jumps in it then add no
    /// card, also when it opens too soon after the match to be told from a live one.</summary>
    [Theory]
    [InlineData("m1", 1.2, false)]
    [InlineData("m1", 1.2, true)]
    [InlineData("m1", 30, false)]
    [InlineData("m1", 30, true)]
    [InlineData("old", 1.2, false)]
    [InlineData("old", 1.2, true)]
    [InlineData("old", 30, false)]
    [InlineData("old", 30, true)]
    public void A_replay_opened_from_the_score_screen_adds_nothing(string endsWith, double opensAfter, bool saved)
    {
        var r = Heard(Start(), End());
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        if (saved)
        {
            r.FileLanded(_now);
            Pass(SaveReminder.GotItFor);
        }

        r.On(Leave(endsWith));
        Assert.Equal(ReminderShows.Nothing, r.Shows);
        _now = _now.AddSeconds(opensAfter);
        foreach (var n in (StatsApiEvent[])[.. Watch("old"), .. Seek("old"), .. Seek("old")])
        {
            r.On(n);
            Pass(SaveReminder.Grace);
            Assert.Equal(ReminderShows.Nothing, r.Shows);
        }
        r.On(Leave("old"));
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        r.On(Start("live"));
        r.On(End("live"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
    }

    /// <summary>Not known: does the game also send ReplayCreated when the player saves? If so, it is still a match, and so is the next one.</summary>
    [Fact]
    public void Saving_during_a_match_does_not_make_it_a_replay()
    {
        Assert.Equal(ReminderShows.SaveIt, Heard(Start(), Opened, new(Kind.MatchInitialized, "m1"), End()).Shows); // no file came
        Assert.Equal(ReminderShows.SaveIt, Heard(Start(), End(), Opened, Leave(), Start("m2"), End("m2")).Shows);
        Assert.Equal(ReminderShows.SaveIt, Heard(Start(), End(), Leave(), Opened, Start("m2"), End("m2")).Shows); // written on leaving
        Assert.Equal(ReminderShows.SaveIt, Heard(Opened, Leave(), Start("m2"), End("m2")).Shows); // in a match whose start was not seen
    }

    [Fact]
    public void Each_coach_has_its_own_line_and_got_it_is_the_same()
    {
        var lines = Enum.GetValues<CoachId>().Select(c => SaveReminder.Line(ReminderShows.SaveIt, c, PlayerPronouns.NotSet)).ToList();
        Assert.Equal(6, lines.Distinct().Count());
        Assert.All(lines, l => Assert.StartsWith("Save the replay before you leave", l));
        Assert.Equal(["queen", "king", "queen", "superstar"], Enum.GetValues<PlayerPronouns>().Select(p => SaveReminder.Line(ReminderShows.SaveIt, CoachId.Vanessa, p).Split(' ')[^1].TrimEnd('.')));
        Assert.Equal([", bro.", ", bro.", ", okay?", ", okay?"], Enum.GetValues<PlayerPronouns>().Select(p => SaveReminder.Line(ReminderShows.SaveIt, CoachId.Jason, p)["Save the replay before you leave".Length..]));
        Assert.All(Enum.GetValues<CoachId>(), c => Assert.Equal("Got it.", SaveReminder.Line(ReminderShows.GotIt, c, PlayerPronouns.NotSet)));
    }

    // ---- In the app ----

    static readonly Settings On = new() { SaveReminder = true, SaveReminderAsked = true };
    readonly List<Settings> _saves = [];
    readonly List<int> _played = [];
    readonly List<string> _log = [];

    /// <summary>The app with this file for each replay folder, and nothing written to the real settings.</summary>
    Task Ui(Settings settings, Action<CouchDebrief.App.App> test) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            CouchDebrief.App.App app = new()
            {
                _vm = new MainViewModel(settings), After = After, SaveSettings = s => { _saves.Add(s); return true; },
                StatsApiSetup = s => new(Ini(s.ReplayFolderOverride ?? "old")),
                PlayReminder = volume => { _played.Add(volume); return Task.FromResult(ChimeResult.Played); }, Log = _log.Add,
            };
            test(app);
            app._statsApi.Stop();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    void PlayToTheEnd(CouchDebrief.App.App app)
    {
        app.Remind(r => r.On(Start()));
        app.Remind(r => r.On(End()));
        Pass(SaveReminder.Grace);
    }

    static readonly string Stamp = @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d ";

    [Fact]
    public Task The_band_shows_with_one_sound_and_got_it_is_silent() => Ui(On with { ReminderVolume = 45 }, app =>
    {
        app.Remind(r => r.On(Start()));
        app.Remind(r => r.On(End()));
        Assert.Equal(ReminderShows.Nothing, app._vm!.Reminder);
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, app._vm.Reminder);
        Assert.Equal([45], _played);

        app.Remind(r => r.FileLanded(DateTime.UtcNow));
        Assert.Equal(ReminderShows.GotIt, app._vm.Reminder);
        Pass(SaveReminder.GotItFor);
        Assert.Equal(ReminderShows.Nothing, app._vm.Reminder);
        Assert.Single(_played);
        Assert.Equal(["reminder due, window in the tray, sound 45%", "reminder gone, saved"], _log);
    });

    [Fact]
    public Task With_the_sound_off_only_the_band_shows() => Ui(On with { ReminderSound = false }, app =>
    {
        PlayToTheEnd(app);
        Assert.Equal(ReminderShows.SaveIt, app._vm!.Reminder);
        Assert.Empty(_played);
        app.Remind(r => r.On(Leave()));
        Assert.Equal(["reminder due, window in the tray, sound off", "reminder gone, left"], _log);
    });

    [Theory]
    [InlineData(false, "reminder sound could not play")]
    [InlineData(true, "reminder sound skipped, one was already playing")] // "Hear it" at that moment
    public Task A_sound_that_does_not_play_is_logged_with_the_reason_and_the_band_still_shows(bool busy, string why) => Ui(On, app =>
    {
        app.PlayReminder = _ => Task.FromResult(busy ? ChimeResult.Skipped : ChimeResult.Failed);
        PlayToTheEnd(app);
        Assert.Equal(ReminderShows.SaveIt, app._vm!.Reminder);
        Assert.Equal(["reminder due, window in the tray, sound 70%", why], _log);
    });

    [Fact]
    public Task A_log_that_cannot_be_written_changes_nothing() => Ui(On, app =>
    {
        app.Log = line => CrashLog.Note(line, _root); // a folder, not a file
        PlayToTheEnd(app);
        Assert.Equal((ReminderShows.SaveIt, 1), (app._vm!.Reminder, _played.Count));
        app.Remind(r => r.On(Leave()));
        Assert.Equal(ReminderShows.Nothing, app._vm.Reminder);
    });

    [Fact]
    public void The_log_adds_lines_with_the_local_time_and_starts_again_when_it_is_big()
    {
        var file = Path.Combine(_root, "logs", "app.log");
        CrashLog.Note("one", file);
        CrashLog.Note("two", file);
        var lines = File.ReadAllLines(file);
        Assert.Equal(2, lines.Length);
        Assert.Matches(Stamp + "one$", lines[0]);
        Assert.Equal(DateTimeOffset.Now.Offset, DateTimeOffset.Parse(lines[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture).Offset);

        File.WriteAllText(file, new string('x', 64 * 1024 + 1));
        CrashLog.Note("after", file);
        Assert.Matches(Stamp + "after$", Assert.Single(File.ReadAllLines(file)));
    }

    /// <summary>A window that comes up or takes the focus would minimise a game in full screen.</summary>
    [Theory, InlineData("in the tray"), InlineData("minimized"), InlineData("visible")]
    public Task The_window_stays_as_the_player_left_it(string how) => Ui(On, app =>
    {
        var w = new MainWindow { DataContext = app._vm };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        JohnTests.Away(w); // the game is in front
        if (how == "in the tray") w.Hide();
        if (how == "minimized") w.WindowState = WindowState.Minimized;
        Dispatcher.UIThread.RunJobs();
        var changes = new List<string>();
        w.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty || e.Property == WindowBase.IsActiveProperty) changes.Add(e.Property.Name); };
        w.Activated += (_, _) => changes.Add("activated");
        Assert.Equal(how, CouchDebrief.App.App.WindowIs(w));

        PlayToTheEnd(app);
        app.Remind(r => r.FileLanded(DateTime.UtcNow));
        Dispatcher.UIThread.RunJobs();
        Pass(SaveReminder.GotItFor);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(changes);
        Assert.Equal(how, CouchDebrief.App.App.WindowIs(w));
        Assert.Single(_played);
        w.Close();
    });

    [Fact]
    public Task Turned_off_it_never_shows_whatever_the_game_says() => Ui(new Settings(), app =>
    {
        // Another feature keeps the events coming.
        app.StatsApiSetup = _ => new(Ini("old")) { Needed = _ => true };
        PlayToTheEnd(app);
        Assert.Equal(ReminderShows.Nothing, app._vm!.Reminder);
        Assert.Empty(_played);

        app._vm.GameRunning = true;
        app._vm.Settings = On;
        PlayToTheEnd(app);
        Assert.Equal(ReminderShows.SaveIt, app._vm.Reminder);
        app._vm.Settings = new();
        app.SyncStatsApi(); // what a change of the settings calls
        Assert.Equal(ReminderShows.Nothing, app._vm.Reminder);
        Assert.Equal("reminder gone, reset", _log[^1]);
    });

    [Fact]
    public Task A_lost_connection_takes_the_band_away() => Ui(On, app =>
    {
        PlayToTheEnd(app);
        app.OnStatsApiStatus(StatsApiStatus.Connected);
        Assert.Equal(ReminderShows.SaveIt, app._vm!.Reminder);
        app.OnStatsApiStatus(StatsApiStatus.Connecting);
        Assert.Equal(ReminderShows.Nothing, app._vm.Reminder);
        Assert.Equal("reminder gone, reset", _log[^1]);
    });

    // ---- The game's file ----

    const string Section = "[TAGame.MatchStatsExporter_TA]";
    string Ini(string folder) => Path.Combine(_root, folder, "TAStatsAPI.ini");
    void Write(string folder, string rate)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Ini(folder), $"{Section}\nPacketSendRate={rate}\nPort=1\n");
    }
    string Rate(string folder) => Regex.Match(File.ReadAllText(Ini(folder)), "PacketSendRate=(.*)").Groups[1].Value;

    [Fact]
    public Task Turning_it_on_and_off_changes_the_file_and_other_settings_do_not() => Ui(new Settings(), app =>
    {
        Write("old", "0");
        var (result, on) = app.ApplySettings(On);
        Assert.Equal((Result.Ok, On with { StatsApiPreviousRate = "0" }), (result, on));
        Assert.Equal(on, _saves[^1]);
        Assert.Equal("1", Rate("old"));

        app._vm!.Settings = on;
        File.Delete(Ini("old"));
        var named = on with { CoachFirstName = "Agnes" };
        Assert.Equal((Result.Ok, named), app.ApplySettings(named));
        Assert.Equal(named, _saves[^1]);
        Assert.False(File.Exists(Ini("old")));

        Write("old", "1");
        Assert.Equal((Result.Ok, new Settings { SaveReminderAsked = true }), app.ApplySettings(on with { SaveReminder = false }));
        Assert.Equal("0", Rate("old"));
    });

    [Fact]
    public Task Settings_that_cannot_be_saved_still_apply_unless_the_game_file_is_part_of_it() => Ui(new Settings(), app =>
    {
        Write("old", "0");
        app.SaveSettings = _ => false;
        var named = new Settings { CoachFirstName = "Agnes" };
        Assert.Equal((Result.Ok, named), app.ApplySettings(named));
        Assert.Equal((Result.NotSaved, new Settings()), app.ApplySettings(On));
        Assert.Equal("0", Rate("old"));
    });

    [Fact]
    public Task Turned_off_counts_while_the_file_is_held() => Ui(On with { StatsApiPreviousRate = "0" }, app =>
    {
        Write("old", "1");
        File.SetAttributes(Ini("old"), FileAttributes.ReadOnly);
        var (result, off) = app.ApplySettings(app._vm!.Settings with { SaveReminder = false });
        File.SetAttributes(Ini("old"), FileAttributes.Normal);
        Assert.Equal((Result.Ok, false, "0"), (result, off.SaveReminder, off.StatsApiPreviousRate));
        app._vm.Settings = off;
        app.RepairStatsApi(); // the game closed
        Assert.Equal("0", Rate("old"));
        Assert.Null(app._vm.Settings.StatsApiPreviousRate);
    });

    [Fact]
    public Task A_new_replay_folder_puts_the_old_ones_rate_back_first() => Ui(On with { StatsApiPreviousRate = "0" }, app =>
    {
        Write("old", "1");
        Write("new", "0.0");
        app.SaveSettings = s => { _saves.Add(s); if (s.ReplayFolderOverride is null && s.StatsApiPreviousRate is null) Assert.Equal("0.0", Rate("new")); return true; };
        var (result, moved) = app.ApplySettings(app._vm!.Settings with { ReplayFolderOverride = "new" });
        Assert.Equal((Result.Ok, "0.0", "new"), (result, moved.StatsApiPreviousRate, moved.ReplayFolderOverride));
        Assert.Equal(("0", "1"), (Rate("old"), Rate("new")));
        Assert.Equal(moved, _saves[^1]);
    });

    [Fact]
    public Task A_new_replay_folder_waits_while_the_old_file_is_held() => Ui(On with { StatsApiPreviousRate = "0" }, app =>
    {
        Write("old", "1");
        Write("new", "0");
        File.SetAttributes(Ini("old"), FileAttributes.ReadOnly);
        var now = app._vm!.Settings;
        Assert.Equal((Result.Locked, now), app.ApplySettings(now with { ReplayFolderOverride = "new" }));
        File.SetAttributes(Ini("old"), FileAttributes.Normal);
        Assert.Equal(("1", "0"), (Rate("old"), Rate("new")));
    });

    [Fact]
    public Task A_new_folder_that_does_not_work_leaves_the_old_one_on() => Ui(On with { StatsApiPreviousRate = "0" }, app =>
    {
        Write("old", "1");
        var now = app._vm!.Settings;
        Assert.Equal((Result.NoFolder, now), app.ApplySettings(now with { ReplayFolderOverride = "nowhere" }));
        Assert.Equal("1", Rate("old"));
        Assert.Equal(now, _saves[^1]);
    });

    [Fact]
    public Task An_old_folder_that_is_gone_does_not_stop_the_new_one() => Ui(On with { StatsApiPreviousRate = "7" }, app =>
    {
        Write("new", "0");
        var (result, moved) = app.ApplySettings(app._vm!.Settings with { ReplayFolderOverride = "new" });
        Assert.Equal((Result.Ok, "0"), (result, moved.StatsApiPreviousRate));
        Assert.Equal("1", Rate("new"));
    });

    [Fact]
    public Task The_app_says_restart_only_until_the_game_does() => Ui(new Settings(), app =>
    {
        Write("old", "0");
        var started = DateTime.Now.AddMinutes(-5);
        app._vm = new MainViewModel(new Settings()) { GameStartedAt = () => started, ApplySettings = app.ApplySettings };
        app.SyncStatsApi();
        Assert.Equal(StatsApiStage.GameClosed, app._vm.StatsApi);

        app._vm.GameRunning = true;
        app._vm.Settings = app.ApplySettings(On).Settings;
        app.SyncStatsApi();
        Assert.Equal(StatsApiStage.NeedsRestart, app._vm.StatsApi);

        app._vm.GameRunning = false;
        app.SyncStatsApi();
        Assert.Equal(StatsApiStage.GameClosed, app._vm.StatsApi);
        started = DateTime.Now.AddMinutes(1);
        app._vm.GameRunning = true;
        app.SyncStatsApi();
        Assert.Equal(StatsApiStage.Connecting, app._vm.StatsApi);
    });
}
