using CouchDebrief.RocketLeague;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;

namespace CouchDebrief.Tests;

/// <summary>Which "match" is a saved replay on screen, with the events in the order the real game sends them.</summary>
public sealed class MatchTrackerTests
{
    TimeSpan _now = TimeSpan.FromHours(1);
    readonly MatchTracker _t;
    public MatchTrackerTests() => _t = new(() => _now);

    static readonly TimeSpan Late = MatchTracker.ReplayStarts + TimeSpan.FromMilliseconds(1);
    void Start(string guid) { _t.On(new(Kind.MatchInitialized, guid)); _t.On(new(Kind.MatchCreated, guid)); }
    void Destroyed(string guid) => _t.On(new(Kind.MatchDestroyed, guid));
    void Created() => _t.On(new(Kind.ReplayCreated, "", FileName: "a"));
    void Open(string guid) { Created(); _now += TimeSpan.FromSeconds(0.4); Start(guid); }

    [Fact]
    public void A_replay_stays_one_through_jumps_and_a_second_replay()
    {
        Open("a");
        Assert.Equal("a", _t.Viewing);
        for (var i = 0; i < 3; i++)
        {
            _now += TimeSpan.FromMinutes(1);
            Destroyed("a");
            Assert.Equal("a", _t.Viewing);
            Start("a");
            Assert.Equal("a", _t.Viewing);
        }
        Destroyed("a");
        _now += TimeSpan.FromSeconds(1.2);
        Open("b");
        Assert.Equal("b", _t.Viewing);
        Destroyed("b");
        Open("b"); // the same one again
        Assert.Equal("b", _t.Viewing);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Another_match_is_real_at_once(bool left)
    {
        Open("a");
        if (left) Destroyed("a");
        Start("live");
        Assert.Null(_t.Viewing);
    }

    /// <summary>The player left a match, watched what was saved of it, and goes back in.</summary>
    [Fact]
    public void The_same_match_long_after_the_replay_is_real()
    {
        Open("a");
        Destroyed("a");
        _now += Late;
        Start("a");
        Assert.Null(_t.Viewing);
    }

    [Fact]
    public void A_match_that_starts_long_after_the_replay_opened_is_real()
    {
        Created();
        _now += Late;
        Start("live");
        Assert.Null(_t.Viewing);
    }

    [Fact]
    public void Only_the_first_start_is_the_replay()
    {
        Created();
        _t.On(new(Kind.MatchCreated, "")); // offline, or a live match whose name comes with the second event
        Assert.Null(_t.Viewing);
        Start("live");
        Assert.Null(_t.Viewing);
    }

    /// <summary>A private match that follows by itself: the end of the last one has the guid of the next, whose first start event has none.</summary>
    [Fact]
    public void A_match_that_follows_by_itself_is_real_and_ends_like_any_other()
    {
        Start("a");
        Destroyed("b");
        _now += Late;
        Created(); // if the game says it on saving too: this is during b
        _t.On(new(Kind.MatchCreated, ""));
        _t.On(new(Kind.MatchInitialized, "b"));
        Assert.Null(_t.Viewing);
        Destroyed("b"); // left
        _now += Late;
        Open("a");
        Assert.Equal("a", _t.Viewing);
    }

    /// <summary>"View now" on the score screen: the replay opens within a second of leaving, with the guid of the match just left.</summary>
    [Theory]
    [InlineData("a", true)]
    [InlineData("b", false)] // only that guid: another one is a live match
    [InlineData("", false)]
    public void Right_after_leaving_only_that_match_is_the_replay(string starts, bool replay)
    {
        Start("a");
        _t.On(new(Kind.MatchEnded, "a", 1));
        Destroyed("a");
        Destroyed("late"); // of another match: the one just left is still a
        _now += TimeSpan.FromSeconds(0.94);
        Created();
        _now += TimeSpan.FromSeconds(0.4);
        Start(starts);
        Assert.Equal(replay ? "a" : null, _t.Viewing);
        if (!replay) return;
        Destroyed("a"); // a jump
        Start("a");
        Assert.Equal("a", _t.Viewing);
        Destroyed("a");
        Start("live");
        Assert.Null(_t.Viewing);
    }

    [Fact]
    public void A_live_match_that_takes_the_place_of_a_replay_is_real()
    {
        Open("a");
        Destroyed("live");
        Assert.Null(_t.Viewing);
        Created();
        _t.On(new(Kind.MatchCreated, ""));
        _t.On(new(Kind.MatchInitialized, "live"));
        Assert.Null(_t.Viewing);
    }

    /// <summary>If the game says ReplayCreated on saving too: the running match, and the next one, stay real.</summary>
    [Fact]
    public void Saving_a_match_is_not_watching_it()
    {
        Start("live");
        Created();
        Start("live");
        Assert.Null(_t.Viewing);
        Destroyed("live");
        Start("next");
        Assert.Null(_t.Viewing);

        Destroyed("next");
        Created(); // the file is written on leaving
        Start("third");
        Assert.Null(_t.Viewing);

        _t.Lost();
        Created(); // in a match that began before the connection
        Destroyed("unseen");
        Start("fourth");
        Assert.Null(_t.Viewing);
    }
}
