using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>What happens between a goal and the next kickoff is not play, so it must not reach the numbers the coach quotes.</summary>
public class AfterGoalTests
{
    /// <summary>80 s of play with nothing to count, a goal, then <paramref name="after"/>: what it adds must stay out of <paramref name="key"/>.</summary>
    static double AfterAGoal(string key, Action<FakeReplay> after, bool likeTheScript = false)
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Player(3, "opp", 1).Boost(1, 128)
            .Ball(0, 0).Car(1, -1500, -1500).Car(2, 1500, -3000).Car(3, 3000, 3000).Frame(0, delta: 0).Ball(0, 500);
        for (var i = 1; i <= 160; i++) r.Frame(i * 0.5, 0.5);
        after(r.Goal(1).Frame(80.5, 0.5));
        return ReplayAnalyzer.Analyze(r.Build(), "f", FakeReplay.Me, likeTheScript)!.Players["me"][key];
    }

    static void Wait(FakeReplay r) { for (var i = 1; i <= 40; i++) r.Frame(80.5 + i * 0.5, 0.5); }

    [Fact]
    public void Last_man() => Assert.Equal(0, AfterAGoal("pct_last_man", r => Wait(r.Ball(0, -5200).Car(1, -1500, -4000))));

    /// <summary>The parity test's way of counting is still the script's.</summary>
    [Fact]
    public void Like_the_script_it_counts() => Assert.Equal(20, AfterAGoal("pct_last_man", r => Wait(r.Ball(0, -5200).Car(1, -1500, -4000)), likeTheScript: true));

    [Fact]
    public void Whiffs() => Assert.Equal(0, AfterAGoal("whiffs", r =>
    {
        r.Ball(0, 1000).Car(1, -4000, 1000, z: 93).Frame(80.6).Car(1, -250, 1000, z: 93, vx: 1000).Frame(85).Car(1, -150, 1000, z: 93, vx: 1000).Frame(85.1);
        for (var i = 1; i <= 8; i++) r.Car(1, 100 * i, 1000, z: 93, vx: 1000).Frame(85.1 + i / 10.0);
    }));

    [Fact]
    public void Zero_boost() => Assert.Equal(0, AfterAGoal("pct_zero_boost", r => Wait(r.Ball(0, -5200).Boost(1, 0))));

    [Fact]
    public void Double_commits() => Assert.Equal(0, AfterAGoal("double_commits", r => r.Ball(0, -3000, z: 17).Frame(80.6)
        .Car(1, -300, -3000, vx: 1200).Car(2, 300, -3000, vx: -1200).Frame(85).Ball(0, -3000, z: 17, vy: 2000).Frame(85.1).Frame(85.2)));

    [Fact]
    public void Shot_attempts() => Assert.Equal(0, AfterAGoal("shot_attempts", r =>
        r.Ball(0, 1000, vy: 2000).Frame(80.6).Touches(1, 1).Frame(81).Frame(81.1).Frame(81.2).Frame(81.3)));

    /// <summary>The goals against are read at the goal itself, so leaving out the time after one moves none of them.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void The_goals_against_stay_where_they_were(bool likeTheScript)
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Player(3, "opp", 1)
            .Ball(0, 0).Car(1, 0, -2000).Car(2, 0, 0).Car(3, 0, 4000).Boost(1, 255).Frame(0, delta: 0).Ball(0, 500).Frame(1).Goal(1).Frame(10)
            .Ball(0, -5200).Car(1, 0, -4000).Boost(1, 0).Frame(11).Goal(1).Frame(12)                       // before the next kickoff
            .Ball(0, 0).Frame(20).Ball(0, -500).Car(1, 0, 3000).Frame(21).Goal(1).Frame(30)                 // ahead of my teammate
            .Ball(0, 0).Frame(40).Demolish(1, by: 3).Frame(41).Gone(1).Frame(41.1).Goal(1).Frame(42);       // no kickoff yet, demolished
        var g = ReplayAnalyzer.Analyze(r.Build(), "f", FakeReplay.Me, likeTheScript)!;
        ConcededGoal[] places = [new(10, -2000, 3120, 100, true, 0), new(12, -4000, 1120, 0, true, 0), new(30, 3000, 8120, 0, false, 0)];
        Assert.Equal(places, g.Conceded);
        Assert.Equal([.. places.Select(p => new ConcededMoment(p.TimeSeconds, p, BoostKnown: true)), new(42, null, false, Demolished: true)], g.ConcededMoments!.Select(m => m with { StartFrame = null }));
    }

    /// <summary>The next kickoff starts a new clock: a double commit within 3 s of it is a kickoff one.</summary>
    [Fact]
    public void The_kickoff_after_a_goal_is_a_kickoff() => Assert.Equal(1, AfterAGoal("dc_kickoff", r =>
    {
        Wait(r.Ball(0, -5200));
        r.Ball(0, 0).Frame(101).Ball(0, -500, z: 17).Car(1, -300, -500, vx: 1200).Car(2, 300, -500, vx: -1200).Frame(101.1)
            .Ball(0, -500, z: 17, vy: 2000).Frame(101.2).Frame(101.3);
    }));
}
