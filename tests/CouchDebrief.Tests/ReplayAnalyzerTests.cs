using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

public class ReplayAnalyzerTests
{
    [Fact]
    public void Double_commit_needs_both_going_for_a_ball_that_gets_played_and_counts_once_per_play()
    {
        // Team 0 defends -y, so a ball at y = -3000 is in their defensive third. The ball's velocity jumping is a touch.
        var replay = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0)
            .Ball(0, -3000, z: 17).Car(1, 0, -4500).Car(2, 1000, -4500).Frame(0, delta: 0)
            // play 1, right after the kickoff: we both drive at it and it gets hit. One double commit, not strict.
            .Car(1, -300, -3000, vx: 800).Car(2, 300, -3000, vx: -800).Frame(0.1)
            .Ball(0, -3000, z: 17, vy: 2000).Frame(0.2)
            // my mate drifts out and back within 1.5 s and it is hit again: still the same play, not counted again
            .Car(2, 2000, -3000, vx: -800).Frame(0.4)
            .Car(2, 300, -3000, vx: -800).Frame(0.6)
            .Ball(0, -3000, z: 17).Frame(0.7)
            .Car(1, 0, -4500, vx: 0).Car(2, 2000, -4500, vx: 0).Frame(1.0)
            // play 2: the ball is hit while my mate is next to it but not going for it (rotating past): no double commit
            .Car(1, -300, -3000, vx: 800).Car(2, 300, -3000).Frame(5.0)
            .Ball(0, -3000, z: 17, vy: 2000).Frame(5.1)
            .Car(1, 0, -4500, vx: 0).Car(2, 2000, -4500, vx: 0).Frame(5.2)
            // play 3: both flat out at it; nothing until the ball is played, then one strict double commit
            .Car(1, -300, -3000, vx: 1200).Car(2, 300, -3000, vx: -1200).Frame(8.0)
            .Frame(8.1)
            .Ball(0, -3000, z: 17).Frame(8.2)
            .Build();

        var me = ReplayAnalyzer.Analyze(replay, "fake.replay", FakeReplay.Me)!.Players["me"];

        Assert.Equal(2, me["double_commits"]);
        Assert.Equal(1, me["dc_strict"]);
        Assert.Equal((2, 0, 0), (me["dc_def"], me["dc_mid"], me["dc_off"]));
        Assert.Equal(1, me["dcs_def"]);
        Assert.Equal((0, 2, 0), (me["dc_ahead"], me["dc_tied"], me["dc_behind"]));
        Assert.Equal(1, me["dc_kickoff"]);
    }

    /// <summary>The game sends the property when it changes: true once is enough, and a replay that never sends it had no overtime.</summary>
    [Theory, InlineData(new bool[0], false), InlineData(new[] { false }, false), InlineData(new[] { false, true }, true), InlineData(new[] { true, false }, true)]
    public void Overtime_is_what_the_replay_says(bool[] sent, bool overtime)
    {
        var replay = new FakeReplay().Player(1, "me", 0).Player(2, "opp", 1).Ball(0, 0).Car(1, 0, -4500).Car(2, 0, 4500).Frame(0, delta: 0);
        for (var i = 0; i < sent.Length; i++) replay.Overtime(sent[i]).Frame(1 + i);
        Assert.Equal(overtime, ReplayAnalyzer.Analyze(replay.Frame(10).Build(), "fake.replay", FakeReplay.Me)!.Overtime);
    }

    [Fact]
    public void Two_cars_next_to_an_untouched_ball_are_no_double_commit()
    {
        var replay = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0)
            .Ball(0, -3000, z: 17).Car(1, 0, -4500).Car(2, 1000, -4500).Frame(0, delta: 0)
            .Car(1, -300, -3000, vx: 800).Car(2, 300, -3000, vx: -800).Frame(4.0)
            .Frame(4.1).Frame(4.2)
            .Build();

        var me = ReplayAnalyzer.Analyze(replay, "fake.replay", FakeReplay.Me)!.Players["me"];

        Assert.Equal(0, me["double_commits"]);
        Assert.Equal(0, me["dc_strict"]);
    }

    [Fact]
    public void Per_second_metrics_still_follow_the_cars()
    {
        // Team 0 defends -y, so a ball at y = -3000 is in their defensive third.
        var replay = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0)
            .Ball(0, -3000, z: 17).Car(1, 0, -4500).Car(2, 1000, -4500).Frame(0, delta: 0)
            .Car(1, -300, -3000, vx: 500).Car(2, 300, -3000).Frame(0.1)
            .Car(2, 300, -3000, vx: -500).Frame(0.2)
            .Frame(0.3)
            .Car(2, 2000, -3000, vx: -500).Frame(0.4)
            .Car(2, 300, -3000, vx: -500).Frame(5)
            .Build();

        var me = ReplayAnalyzer.Analyze(replay, "fake.replay", FakeReplay.Me)!.Players["me"];

        Assert.Equal(300, me["avg_dist_ball"]);
        Assert.Equal(940, me["avg_mate_dist"]);   // 600 uu in four frames, 2300 in one
        Assert.Equal(0, me["pct_last_man"]);
        Assert.Equal(100, me["pct_def_third"]);
        Assert.Equal(0, me["whiffs"]);
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 0, 1)]
    public void Close_pass_is_a_whiff_unless_someone_touches_the_ball(bool touch, int whiffs, int shotAttempts)
    {
        // I drive past the ball at 1000 uu/s, 150 uu away at the closest. With a touch, the ball then heads at their goal.
        var replay = new FakeReplay().Player(1, "me", 0)
            .Ball(0, 1000).Car(1, -4000, 1000, z: 93).Frame(0, delta: 0)
            .Car(1, -250, 1000, z: 93, vx: 1000).Frame(4.0)
            .Car(1, -150, 1000, z: 93, vx: 1000).Frame(4.1);
        if (touch) replay.Touches(1, 1).Ball(0, 1000, vy: 2000);
        replay.Car(1, 150, 1000, z: 93, vx: 1000).Frame(4.2);
        for (var i = 3; i <= 8; i++) replay.Car(1, 100 * i, 1000, z: 93, vx: 1000).Frame(4 + i / 10.0);

        var me = ReplayAnalyzer.Analyze(replay.Build(), "fake.replay", FakeReplay.Me)!.Players["me"];

        Assert.Equal(whiffs, me["whiffs"]);
        Assert.Equal(0, me["whiff_def"] + me["whiff_off"]);   // it happened in the middle third
        Assert.Equal(touch ? 1 : 0, me["touches"]);
        Assert.Equal(shotAttempts, me["shot_attempts"]);
        Assert.Equal(shotAttempts, me["missed_shots"]);       // the game counted no shot
    }

    /// <summary>
    /// A demolition next to a missed ball makes it no whiff, also the second one of a player whose new car got the old car's actor id.
    /// </summary>
    [Theory, InlineData(false, 1), InlineData(true, 0)]
    public void A_second_demolition_on_a_reused_car_id_still_counts(bool again, int whiffs)
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "them", 1)
            .Ball(0, 1000).Car(1, -4000, 1000, z: 93).Car(2, 0, -4000).Frame(0, delta: 0)
            .Demolish(2, by: 1).Frame(0.5).Gone(2).Frame(0.6).Respawn(2).Car(2, 0, -4000).Frame(3.6)
            .Car(1, -250, 1000, z: 93, vx: 1000).Frame(4.0);
        if (again) r.Demolish(2, by: 1);
        r.Car(1, -150, 1000, z: 93, vx: 1000).Frame(4.1);
        for (var i = 2; i <= 8; i++) r.Car(1, i == 2 ? 150 : 100 * i, 1000, z: 93, vx: 1000).Frame(4 + i / 10.0);

        Assert.Equal(whiffs, ReplayAnalyzer.Analyze(r.Build(), "fake.replay", FakeReplay.Me)!.Players["me"]["whiffs"]);
    }

    /// <summary>
    /// The report sits on the attacker's car: its second demolition makes the miss next to it no whiff, a keyframe that repeats the first does not.
    /// </summary>
    [Theory, InlineData(false, 1), InlineData(true, 0)]
    public void A_second_demolition_by_a_living_car_still_counts(bool again, int whiffs)
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "them", 1).Player(3, "mate", 0)
            .Ball(0, 1000).Car(1, -4000, 1000, z: 93).Car(2, 0, -4000).Car(3, 500, -4000).Frame(0, delta: 0)
            .Demolish(2, by: 3, on: 3).Frame(0.5).Gone(2).Frame(0.6).Respawn(2).Car(2, 0, -4000).Frame(3.6)
            .Car(1, -250, 1000, z: 93, vx: 1000).Frame(4.0);
        if (again) r.Demolish(2, by: 3, on: 3); else r.RepeatDemolish();
        r.Car(1, -150, 1000, z: 93, vx: 1000).Frame(4.1);
        for (var i = 2; i <= 8; i++) r.Car(1, i == 2 ? 150 : 100 * i, 1000, z: 93, vx: 1000).Frame(4 + i / 10.0);

        Assert.Equal(whiffs, ReplayAnalyzer.Analyze(r.Build(), "fake.replay", FakeReplay.Me)!.Players["me"]["whiffs"]);
    }

    /// <summary>
    /// I drive at the ball along +x at 1000 uu/s and pass it 150 uu away at 4.1 s. Options: the ball is hit then
    /// (its velocity jumps), my touch counter arrives at <paramref name="counterAt"/>, my nose points along
    /// <paramref name="yaw"/> instead of where I drive, I jump on the way, an opponent is right next to me.
    /// </summary>
    static double DrivePastWhiffs(bool hit = false, double? counterAt = null, double? yaw = null, bool jump = false, bool opponentClose = false,
        double hitSpeed = 2000)
    {
        var r = new FakeReplay().Player(1, "me", 0);
        if (opponentClose) r.Player(2, "them", 1).Car(2, 0, -4000);
        r.Ball(0, 1000).Car(1, -4000, 1000, z: 93).Frame(0, delta: 0);
        r.Car(1, -250, 1000, z: 93, vx: 1000, yaw: yaw).Frame(4.0);
        if (jump) r.Jump(1);
        if (opponentClose) r.Car(2, -150, 1120, z: 93, vy: -500);
        r.Car(1, -150, 1000, z: 93, vx: 1000, yaw: yaw).Frame(4.1);
        if (hit) r.Ball(0, 1000, vy: hitSpeed);
        for (var i = 2; i <= 15; i++)
        {
            var t = Math.Round(4 + i / 10.0, 1);
            if (counterAt == t) r.Touches(1, 1);
            r.Car(1, -150 + 100 * (i - 1) + 200, 1000, z: 93, vx: 1000, yaw: yaw).Frame(t);
        }
        return ReplayAnalyzer.Analyze(r.Build(), "fake.replay", FakeReplay.Me)!.Players["me"]["whiffs"];
    }

    [Fact]
    public void A_touch_whose_counter_arrives_late_is_not_a_whiff()
    {
        Assert.Equal(1, DrivePastWhiffs(counterAt: 4.9));            // the counter alone comes after the 0.5 s wait
        Assert.Equal(0, DrivePastWhiffs(hit: true, counterAt: 4.9)); // but the ball's velocity jumped while I was at it
    }

    [Fact]
    public void A_touch_in_a_replay_without_touch_counters_is_not_a_whiff() =>
        Assert.Equal(0, DrivePastWhiffs(hit: true));

    [Fact]
    public void Passing_the_ball_without_going_for_it_is_not_a_whiff()
    {
        Assert.Equal(0, DrivePastWhiffs(yaw: Math.PI / 2));           // nose sideways, no jump: just driving by
        Assert.Equal(1, DrivePastWhiffs(yaw: Math.PI / 2, jump: true)); // a jump at it shows intent
    }

    [Fact]
    public void A_close_pass_next_to_an_opponent_is_a_challenge_not_a_whiff()
    {
        Assert.Equal(0, DrivePastWhiffs(opponentClose: true));
    }

    [Fact]
    public void A_small_speed_change_of_a_ball_on_the_floor_is_a_bounce_not_a_touch() =>
        Assert.Equal(1, DrivePastWhiffs(hit: true, hitSpeed: 600));

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Jumping_at_a_shot_and_missing_it_right_before_the_goal_is_a_whiff(bool jump, int whiffs)
    {
        // The ball flies at my goal (team 0 defends -y) and crosses 250 uu in front of me, then goes in.
        // That is wider than a normal whiff and I am not driving straight at it, but I jumped for it.
        var r = new FakeReplay().Player(1, "me", 0)
            .Ball(0, -4000, vy: -3000).Car(1, -4000, -4000).Frame(0, delta: 0)
            .Car(1, -290, -4000, vx: 1000).Frame(4.0);
        if (jump) r.Jump(1);
        r.Car(1, -250, -4000, vx: 1000).Frame(4.1)
            .Goal(1).Car(1, -210, -4000, vx: 1000).Frame(4.2);

        Assert.Equal(whiffs, ReplayAnalyzer.Analyze(r.Build(), "fake.replay", FakeReplay.Me)!.Players["me"]["whiffs"]);
    }

    [Fact]
    public void Replay_without_me_is_not_analysed() =>
        Assert.Null(ReplayAnalyzer.Analyze(new FakeReplay().Player(1, "me", 0).Frame(0).Build(), "fake.replay", "someone else"));

    [Theory] // expected values are what Python's round() returns
    [InlineData(1.05, 1, 1.1)]
    [InlineData(0.25, 1, 0.2)]
    [InlineData(0.35, 1, 0.3)]
    [InlineData(0.75, 1, 0.8)]
    [InlineData(1.15, 1, 1.1)]
    [InlineData(49.95, 1, 50.0)]
    [InlineData(2.675, 2, 2.67)]
    [InlineData(0.125, 2, 0.12)]
    [InlineData(0.375, 2, 0.38)]
    [InlineData(2.5, 0, 2)]
    [InlineData(3.5, 0, 4)]
    public void Rounds_like_Python(double x, int digits, double expected) =>
        Assert.Equal(expected, ReplayAnalyzer.Round(x, digits));

    static RocketLeagueMetrics Game(string file, string date, int length, int teamSize = 2, string result = "W", params string[] others) => new()
    {
        File = file, Date = date, Map = "", Me = "me", Result = result, Score = "2-1", LengthSeconds = length,
        TeamSize = teamSize, MyTeam = 0, Conceded = [],
        Players = others.Prepend("me").ToDictionary(n => n, n => (IReadOnlyDictionary<string, double>)
            ReplaySet.Keys.ToDictionary(k => k.Key, _ => n == "me" ? 4.0 : 1.0)),
    };

    /// <summary>A copy that carries a UTC date where the first has a local one (this machine's offset apart).</summary>
    static string UtcCopyOf(string date)
    {
        var local = DateTime.ParseExact(date, "yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
        return (local - TimeZoneInfo.Local.GetUtcOffset(local)).ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Deliberately stricter than rl_analyze.py: a rematch against the same people with the same score and length is a new game
    /// when both replays are dated minutes apart; copies dated the same, a UTC offset apart, or undated still match.
    /// </summary>
    [Fact]
    public void Same_match_needs_the_same_time_when_both_are_dated()
    {
        var first = Game("first", "2026-12-17 19-00-00", 300, others: ["a", "b", "c"]);
        Assert.True(ReplaySet.SameMatch(first, first with { File = "copy", LengthSeconds = 310 }));
        Assert.True(ReplaySet.SameMatch(first, first with { File = "copy", Date = "2026-12-17 19-02-00" }));
        Assert.True(ReplaySet.SameMatch(first, first with { File = "copy", Date = UtcCopyOf(first.Date) }));
        Assert.True(ReplaySet.SameMatch(first, first with { File = "copy", Date = "" }));
        Assert.False(ReplaySet.SameMatch(first, first with { File = "rematch", Date = "2026-12-17 19-08-00" }));

        (RocketLeagueMetrics, DateTime)[] games =
            [(first, DateTime.UtcNow), (first with { File = "rematch", Date = "2026-12-17 19-08-00" }, DateTime.UtcNow.AddMinutes(9))];
        Assert.Equal(["first", "rematch"], ReplaySet.Select(games).Select(g => g.File));
    }

    [Fact]
    public void Select_drops_the_later_copy_of_a_match_and_other_modes()
    {
        var t = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        (RocketLeagueMetrics, DateTime)[] games =
        [
            (Game("resaved", UtcCopyOf("2026-12-17 19-00-00"), 310, others: ["a", "b", "c"]), t.AddHours(3)),
            (Game("original", "2026-12-17 19-00-00", 300, others: ["a", "b", "c"]), t),
            (Game("rematch", "2026-12-17 19-10-00", 360, others: ["a", "b", "c"]), t.AddHours(1)),
            (Game("threes", "2026-12-16 19-00-00", 300, teamSize: 3, others: ["a", "b", "c", "d", "e"]), t.AddHours(2)),
        ];

        Assert.Equal(["original", "rematch"], ReplaySet.Select(games).Select(g => g.File));
        Assert.Equal(["threes", "original", "rematch"], ReplaySet.Select(games, allModes: true).Select(g => g.File));
        Assert.Equal(["rematch"], ReplaySet.Select(games, last: 1).Select(g => g.File));
        Assert.Equal(["original", "rematch"], ReplaySet.Select(games, allModes: true, since: "2026-12-17").Select(g => g.File));
    }

    [Fact]
    public void Summary_averages_me_and_the_lobby_separately()
    {
        var summary = ReplaySet.Summarize([Game("w", "1", 300, others: ["a", "b", "c"]), Game("l", "2", 300, result: "L", others: ["a", "b", "c"])]);

        Assert.Equal((2, 1, 1), (summary.Games, summary.Wins, summary.Losses));
        Assert.All(summary.Averages, a => Assert.Equal((4, 4, 4, 1), (a.Me, a.MeWins, a.MeLosses, a.Lobby)));
        Assert.Equal(new Shooting(8, 8, 8), summary.ShootingAll);
        Assert.Equal(100, summary.ShootingAll.AccuracyPct);
        Assert.Null(summary.Conceded);
    }

    static double Idle(FakeReplay replay, string who = "mate") =>
        ReplayAnalyzer.Analyze(replay.Build(), "fake.replay", FakeReplay.Me)!.Players[who].GetValueOrDefault("idle_seconds", -1);

    /// <summary>Half-second frames from <paramref name="from"/>, <paramref name="seconds"/> long; I drive back and forth the whole time.</summary>
    static double Run(FakeReplay r, double from, double seconds, Action<double>? each = null)
    {
        for (var t = from + 0.5; t <= from + seconds + 0.01; t += 0.5) { r.Car(1, (int)(t * 2) % 2 * 1000, -2000); each?.Invoke(t); r.Frame(t, 0.5); }
        return from + seconds;
    }

    static FakeReplay TwoCars() => new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Ball(0, 0).Car(1, 0, -2000).Car(2, 0, -4000).Frame(0, delta: 0);

    [Fact]
    public void Standing_still_while_the_ball_is_in_play_is_summed_from_ten_seconds_up()
    {
        var r = TwoCars().Ball(500, 500);
        var t = Run(r, 0, 20);
        r.Car(2, 2000, -4000);
        t = Run(r, t, 9); // a short stop is normal play
        r.Car(2, 0, -4000);
        Run(r, t, 12);
        Assert.Equal(32, Idle(r), 1.0);
        Assert.Equal(-1, Idle(r, "me")); // written only when it happened, so older saved games and the script's keys stay as they are
    }

    [Fact]
    public void Goal_replays_and_kickoff_countdowns_are_not_standing_still()
    {
        var r = TwoCars();
        var t = Run(r, 0, 15); // countdown: the ball waits on its spot
        r.Ball(500, 500);
        t = Run(r, t, 5);
        r.Goal(1).Frame(t += 0.5, 0.5);
        t = Run(r, t, 15, at => r.Ball(at * 10, 3000)); // the goal replay
        r.Ball(0, 0);
        t = Run(r, t, 15); // the next countdown
        r.Ball(500, 500);
        Run(r, t, 5);
        Assert.Equal(-1, Idle(r));
    }

    /// <summary>Regression: overtime starts with a countdown but no goal before it, so its wait counted as standing still.</summary>
    [Fact]
    public void The_wait_before_overtime_is_not_standing_still()
    {
        var r = TwoCars().Ball(500, 500);
        var t = Run(r, 0, 6);
        r.Ball(0, 0);
        t = Run(r, t, 8);
        r.Ball(500, 500);
        Run(r, t, 3);
        Assert.Equal(-1, Idle(r));
    }
}
