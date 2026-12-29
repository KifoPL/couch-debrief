using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.John;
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
        r.LandsOnLeave = true;
        r.On(Leave());
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        // The next real match is not affected.
        r.LandsOnLeave = false;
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

    [Fact]
    public void A_file_that_lands_after_leaving_moves_the_word_to_after_the_match()
    {
        var r = Heard(Start(), End(), Leave());
        r.FileLanded(_now);
        Assert.True(r.LandsOnLeave);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        // The file comes on leaving again: he says nothing at all.
        r.On(Start("m2"));
        r.On(End("m2"));
        Assert.Equal(0, Pass(SaveReminder.Grace));
        r.On(Leave("m2"));
        r.FileLanded(_now);
        Pass(TimeSpan.FromSeconds(10));
        Assert.Equal(ReminderShows.Nothing, r.Shows);
        Assert.True(r.LandsOnLeave);

        // No file at all: that one is gone, for six seconds.
        foreach (var next in new[] { "m3", "m4" })
        {
            r.On(Start(next));
            r.On(End(next));
            r.On(Leave(next));
            Assert.Equal(ReminderShows.Nothing, r.Shows);
            Pass(TimeSpan.FromSeconds(10));
            Assert.Equal(ReminderShows.TooLate, r.Shows);
            if (next == "m3") Pass(TimeSpan.FromSeconds(6)); else r.On(Start("m5")); // the next match closes it too
            Assert.Equal(ReminderShows.Nothing, r.Shows);
        }

        r.FileLanded(_now); // before leaving m5
        Pass(SaveReminder.NextToLeaving);
        Assert.False(r.LandsOnLeave);
    }

    [Fact]
    public void A_file_teaches_nothing_when_he_did_not_ask_or_when_it_comes_too_late()
    {
        var r = Heard(Start());
        r.On(End());
        r.On(Leave()); // gone within the two seconds
        Pass(SaveReminder.Grace);
        r.FileLanded(_now);
        Assert.False(r.LandsOnLeave);

        r = Heard(Start(), End(), Leave());
        Pass(SaveReminder.AfterLeaving);
        r.FileLanded(_now);
        Assert.False(r.LandsOnLeave);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_next_to_leaving_means_the_same_in_either_order(bool fileFirst)
    {
        void Both(SaveReminder r, string match)
        {
            if (fileFirst) r.FileLanded(_now);
            r.On(Leave(match));
            if (!fileFirst) r.FileLanded(_now);
            Pass(SaveReminder.NextToLeaving);
            Pass(SaveReminder.AfterLeaving);
            Assert.Equal(ReminderShows.Nothing, r.Shows);
        }
        var r = Heard(Start(), End());
        Both(r, "m1");
        Assert.True(r.LandsOnLeave); // he had asked, and the file came with the leaving
        r.On(Start("m2"));
        r.On(End("m2"));
        Both(r, "m2");
        Assert.True(r.LandsOnLeave); // quiet, and the file still comes with the leaving

        r = Heard(Start());
        Both(r, "m1");
        Assert.False(r.LandsOnLeave); // he never asked
    }

    [Fact]
    public void A_file_well_before_leaving_drops_what_was_learned()
    {
        var r = Heard(Start());
        r.LandsOnLeave = true;
        r.FileLanded(_now);
        Assert.True(r.LandsOnLeave); // the player may be leaving right now
        Assert.Equal(1, Pass(TimeSpan.FromSeconds(1)));
        Assert.False(r.LandsOnLeave);

        r = Heard(Start(), End());
        r.FileLanded(_now);
        Pass(SaveReminder.NextToLeaving);
        r.On(Leave());
        Assert.False(r.LandsOnLeave);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_soon_after_leaving_belongs_to_that_match_even_in_the_next_one(bool landsOnLeave)
    {
        var r = Heard(Start("a"), End("a"), Leave("a"));
        r.LandsOnLeave = landsOnLeave;
        r.On(Start("b"));
        r.FileLanded(_now);
        Pass(SaveReminder.NextToLeaving);
        Assert.Equal(landsOnLeave, r.LandsOnLeave);
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal(ReminderShows.Nothing, r.Shows);

        // Match b has no file of its own yet.
        r.LandsOnLeave = false;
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
        r.On(Leave());
        r.FileLanded(started.AddDays(-3));
        Assert.False(r.LandsOnLeave);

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
            Pass(SaveReminder.NextToLeaving);
            Pass(SaveReminder.GotItFor);
            _now = _now.AddSeconds(15);
        }
        for (var i = 0; i < NextByItself.Length; i++)
        {
            r.On(NextByItself[i]);
            if (i + 1 == noticedAfter) r.FileLanded(saved);
        }
        Pass(SaveReminder.AfterLeaving);
        if (noticedAfter is 0 or 3) Assert.False(r.LandsOnLeave);

        r.LandsOnLeave = false; // which match the file counts for, not what it teaches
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
    /// card and teach nothing, also when it opens too soon after the match to be told from a live one.</summary>
    [Theory]
    [InlineData("m1", 1.2, false, false)]
    [InlineData("m1", 1.2, false, true)]
    [InlineData("m1", 1.2, true, false)]
    [InlineData("m1", 1.2, true, true)]
    [InlineData("m1", 30, false, false)]
    [InlineData("m1", 30, false, true)]
    [InlineData("m1", 30, true, false)]
    [InlineData("m1", 30, true, true)]
    [InlineData("old", 1.2, false, false)]
    [InlineData("old", 1.2, false, true)]
    [InlineData("old", 1.2, true, false)]
    [InlineData("old", 1.2, true, true)]
    [InlineData("old", 30, false, false)]
    [InlineData("old", 30, false, true)]
    [InlineData("old", 30, true, false)]
    [InlineData("old", 30, true, true)]
    public void A_replay_opened_from_the_score_screen_adds_nothing(string endsWith, double opensAfter, bool saved, bool landsOnLeave)
    {
        var r = Heard(Start(), End());
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
        if (saved)
        {
            r.FileLanded(_now);
            Pass(SaveReminder.NextToLeaving);
            Pass(SaveReminder.GotItFor);
        }
        r.LandsOnLeave = landsOnLeave;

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
        Assert.NotEqual(ReminderShows.SaveIt, r.Shows);
        if (saved || !landsOnLeave) Assert.Equal(ReminderShows.Nothing, r.Shows); // else the match left without a file may still get its "too late"
        Assert.Equal(landsOnLeave, r.LandsOnLeave);

        r.On(Start("live"));
        r.LandsOnLeave = false;
        r.On(End("live"));
        Pass(SaveReminder.Grace);
        Assert.Equal(ReminderShows.SaveIt, r.Shows);
    }

    [Fact]
    public void Leaving_a_watched_replay_says_nothing_and_teaches_nothing()
    {
        var r = Heard();
        r.LandsOnLeave = true;
        foreach (var n in (StatsApiEvent[])[.. Watch(), .. Seek(), End(), Leave()]) { r.On(n); Pass(SaveReminder.Grace); }
        Pass(SaveReminder.AfterLeaving);
        Assert.Equal((ReminderShows.Nothing, true), (r.Shows, r.LandsOnLeave));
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
    public void Each_tone_has_its_own_line_and_got_it_is_the_same()
    {
        foreach (var what in new[] { ReminderShows.SaveIt, ReminderShows.TooLate })
            Assert.Equal(3, Enum.GetValues<CoachTone>().Select(t => SaveReminder.Line(what, t)).Distinct().Count());
        Assert.All(Enum.GetValues<CoachTone>(), t => Assert.Equal("Got it.", SaveReminder.Line(ReminderShows.GotIt, t)));
    }

    // ---- In the app ----

    static readonly Settings On = new() { SaveReminder = true, SaveReminderAsked = true };
    readonly List<Settings> _saves = [];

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
            };
            test(app);
            app._statsApi.Stop();
            app._reminderWindow?.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Fact]
    public Task The_window_is_there_only_while_it_shows() => Ui(On, app =>
    {
        app.Remind(r => r.On(Start()));
        app.Remind(r => r.On(End()));
        Assert.Null(app._reminderWindow);
        Pass(SaveReminder.Grace);
        var w = app._reminderWindow!;
        Assert.True(w.IsVisible);
        var closed = false;
        w.Closed += (_, _) => closed = true;

        app.Remind(r => r.FileLanded(DateTime.UtcNow));
        Assert.Same(w, app._reminderWindow);
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Got it.");
        Assert.False(closed);
        Pass(SaveReminder.GotItFor);
        Assert.True(closed);
        Assert.Null(app._reminderWindow);
    });

    [Fact]
    public Task The_window_never_takes_the_focus_and_holds_a_still_picture() => Ui(On, app =>
    {
        app.Remind(r => r.On(Start()));
        app.Remind(r => r.On(End()));
        Pass(SaveReminder.Grace);
        Dispatcher.UIThread.RunJobs();
        var w = app._reminderWindow!;
        w.UpdateLayout();
        Assert.False(w.ShowActivated);
        Assert.False(w.IsActive);
        Assert.True(w.Topmost);
        Assert.False(w.ShowInTaskbar);
        Assert.DoesNotContain(w.GetVisualDescendants(), v => v is JohnView);
        Assert.Single(w.GetVisualDescendants().OfType<Avalonia.Svg.Skia.Svg>()); // the whole picture
        Assert.Empty(w.Styles);
        Assert.All(w.GetVisualDescendants().OfType<Control>(), c => Assert.Empty(c.Styles)); // so no animation of its own

        // Bottom right: 32 px from the side, the card above the game's icons.
        var screen = w.Screens.Primary!;
        var card = w.GetVisualDescendants().OfType<Border>().Single(b => b.CornerRadius.TopLeft == 14);
        var corner = card.TranslatePoint(new(card.Bounds.Width, card.Bounds.Height), w)!.Value;
        Assert.Equal(screen.Bounds.Right - 32, w.Position.X + corner.X * screen.Scaling, 1.0);
        Assert.Equal(screen.Bounds.Bottom - Gap(screen), w.Position.Y + corner.Y * screen.Scaling, 1.0);
    });

    static double Gap(Avalonia.Platform.Screen screen) => Math.Max(64 * screen.Scaling, 0.09 * screen.Bounds.Height);

    /// <summary>The game's chat and friends icons take the lowest 8% of the screen. A 400x100 card with 8 px of room for the rise.</summary>
    [Theory]
    [InlineData(1920, 1080, 1, 97)]
    [InlineData(1920, 1080, 1.5, 97)]
    [InlineData(1920, 1080, 2, 128)] // 64 scaled is more
    [InlineData(5120, 2160, 1, 194)]
    [InlineData(5120, 2160, 1.5, 194)]
    [InlineData(1280, 600, 1, 64)]
    public void The_card_sits_above_the_games_icons(int width, int height, double scale, int gap)
    {
        var area = new PixelRect(-width, 200, width, height); // a second screen, left of the first
        var at = ReminderWindow.Corner(area, scale, new Size(400, 108), 8);
        Assert.Equal(area.Right - 32 * scale, at.X + 400 * scale, 1.0);
        Assert.Equal(area.Bottom - gap, at.Y + 100 * scale, 1.0);
        Assert.True(gap > 0.08 * height);
    }

    /// <summary>Windows' text size makes the whole card bigger; it stays in its corner.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2.25)]
    public Task The_card_grows_with_the_text_size_and_keeps_its_corner(double scale) => ScreenshotTests.Session.Dispatch(() =>
    {
        foreach (var motion in new[] { false, true }) // with motion the rise uses a transform too
        {
            MainWindow.Motion = motion;
            try
            {
                Size Card(double at, out PixelPoint corner, out Size window)
                {
                    var w = new ReminderWindow(at);
                    w.Say(ReminderShows.SaveIt, On);
                    Dispatcher.UIThread.RunJobs();
                    w.UpdateLayout();
                    var card = w.GetVisualDescendants().OfType<Border>().Single(b => b.CornerRadius.TopLeft == 14);
                    // Without the rise, which may still be running.
                    var root = (Visual)card.Parent!;
                    var toWindow = ((Visual)root.GetVisualParent()!).TransformToVisual(w)!.Value;
                    var (from, to) = (new Point().Transform(toWindow), new Point(card.Bounds.Right, card.Bounds.Bottom).Transform(toWindow));
                    Assert.Equal(new Point(), from);
                    corner = w.Position + PixelPoint.FromPoint(to, w.Screens.Primary!.Scaling);
                    window = w.Bounds.Size;
                    w.Close();
                    return new Size(to.X, to.Y);
                }
                var normal = Card(1, out _, out _);
                var card = Card(scale, out var corner, out var window);
                Assert.Equal(normal.Width * scale, card.Width, scale); // the layout rounds to whole pixels before it scales
                Assert.Equal(normal.Height * scale, card.Height, scale);
                Assert.Equal(window.Width, card.Width, scale);
                Assert.Equal(window.Height - 8 * scale, card.Height, scale); // only the room for the rise is left
                var screen = new Window().Screens.Primary!;
                Assert.Equal(screen.Bounds.Right - 32, corner.X, 1 + scale);
                Assert.Equal(screen.Bounds.Bottom - Gap(screen), corner.Y, 1 + scale);
            }
            finally { MainWindow.Motion = true; }
        }
    }, CancellationToken.None);

    [Fact]
    public void A_window_that_would_catch_clicks_says_so()
    {
        Assert.Null(ReminderWindow.NotThrough(0x08080028, alphaSet: true)); // with styles of its own next to them
        Assert.Contains("alpha", ReminderWindow.NotThrough(0x08080020, alphaSet: false));
        foreach (var missing in new uint[] { 0x20, 0x80000, 0x08000000 })
            Assert.Contains("0x", ReminderWindow.NotThrough(0x08080020 & ~missing, alphaSet: true));
    }

    /// <summary>With animations on it fades out, and then the window is really gone.</summary>
    [Fact]
    public Task The_window_closes_after_its_fade() => ScreenshotTests.Session.Dispatch(async () =>
    {
        var w = new ReminderWindow();
        var closed = new TaskCompletionSource();
        w.Closed += (_, _) => closed.SetResult();
        w.Say(ReminderShows.SaveIt, On);
        Assert.False(w.IsActive);
        w.FadeOut();
        Assert.False(closed.Task.IsCompleted);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Turned_off_it_never_shows_whatever_the_game_says() => Ui(new Settings(), app =>
    {
        // Another feature keeps the events coming.
        app.StatsApiSetup = _ => new(Ini("old")) { Needed = _ => true };
        void Play()
        {
            app.Remind(r => r.On(Start()));
            app.Remind(r => r.On(End()));
            Pass(SaveReminder.Grace);
        }
        Play();
        Assert.Null(app._reminderWindow);

        app._vm!.GameRunning = true;
        app._vm.Settings = On;
        Play();
        Assert.NotNull(app._reminderWindow);
        app._vm.Settings = new();
        app.SyncStatsApi(); // what a change of the settings calls
        Assert.Null(app._reminderWindow);
    });

    [Fact]
    public Task A_lost_connection_closes_the_window() => Ui(On, app =>
    {
        app.Remind(r => r.On(Start()));
        app.Remind(r => r.On(End()));
        Pass(SaveReminder.Grace);
        app.OnStatsApiStatus(StatsApiStatus.Connected);
        Assert.NotNull(app._reminderWindow);
        app.OnStatsApiStatus(StatsApiStatus.Connecting);
        Assert.Null(app._reminderWindow);
    });

    [Fact]
    public Task What_it_learned_about_the_file_is_saved_and_dropped() => Ui(On, app =>
    {
        void Play(string match, bool early = false)
        {
            app.Remind(r => r.On(Start(match)));
            if (early) app.Remind(r => r.FileLanded(DateTime.UtcNow));
            app.Remind(r => r.On(End(match)));
            Pass(SaveReminder.Grace);
        }
        Play("m1");
        app.Remind(r => r.On(Leave("m1")));
        app.Remind(r => r.FileLanded(DateTime.UtcNow));
        Pass(SaveReminder.AfterLeaving);
        Assert.True(Assert.Single(_saves).ReplaysLandOnLeave);
        Assert.True(app._vm!.Settings.ReplaysLandOnLeave);

        Play("m2");
        Assert.Null(app._reminderWindow);
        Play("m3", early: true);
        Pass(SaveReminder.NextToLeaving); // a wait of the reminder that changes what is saved
        Assert.Equal(2, _saves.Count);
        Assert.False(app._vm.Settings.ReplaysLandOnLeave);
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
