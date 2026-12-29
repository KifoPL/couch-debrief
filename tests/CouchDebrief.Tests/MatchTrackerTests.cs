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

    /// <summary>Free play or a bot match, and the online match the player queued for is found: MatchDestroyed names the next match, as measured
    /// when one follows by itself. While that one loads no command may go out: it would throw the player out of an online match.</summary>
    [Fact]
    public void An_online_match_found_during_an_offline_one_is_on_at_once()
    {
        _t.Connected(justStarted: true);
        Start("");
        Assert.True(_t.MayBeInMatch);
        Destroyed("online");
        Assert.True(_t.MayBeInMatch);
        _t.On(new(Kind.MatchCreated, ""));
        Assert.True(_t.MayBeInMatch);
        _t.On(new(Kind.MatchInitialized, "online"));
        Assert.True(_t.MayBeInMatch);
        Destroyed("online");
        Assert.False(_t.MayBeInMatch);
    }

    /// <summary>
    /// A private match left at "Choose team" (the real game, 2026-12-29): its end is the first event with a guid. The same two events can mean
    /// that an online match was found during an offline one, and that one is loading (see above). So it stays a match, and "Show me" stays off,
    /// until the next match ends. Do not relax this before the events of a match found during free play are known.
    /// </summary>
    [Fact]
    public void A_match_left_before_it_had_a_name_stays_on_until_the_next_one_ends()
    {
        _t.Connected(justStarted: true);
        _t.On(new(Kind.MatchCreated, ""));
        _now += TimeSpan.FromSeconds(22.4);
        Destroyed("df");
        _now += TimeSpan.FromMinutes(5);
        Assert.True(_t.MayBeInMatch);
        Start("b");
        Assert.True(_t.MayBeInMatch);
        Destroyed("b");
        Assert.False(_t.MayBeInMatch);
    }

    /// <summary>The app connects at any point of two private matches in a row, then one left at "Choose team", then an offline one: never off while one is on.</summary>
    [Fact]
    public void A_late_connection_never_says_no_match_while_one_is_on()
    {
        (Kind Kind, string Guid, bool InMatch)[] evening =
        [
            (Kind.MatchCreated, "", true), (Kind.MatchInitialized, "a", true), (Kind.MatchEnded, "a", true), (Kind.PodiumStart, "a", true),
            (Kind.MatchDestroyed, "b", true), (Kind.MatchCreated, "", true), (Kind.MatchInitialized, "b", true), (Kind.MatchDestroyed, "b", false),
            (Kind.MatchCreated, "", true), (Kind.MatchDestroyed, "c", true),
            (Kind.MatchCreated, "", true), (Kind.MatchInitialized, "", true), (Kind.MatchEnded, "", true), (Kind.MatchDestroyed, "", false),
        ];
        for (var from = 0; from < evening.Length; from++)
        {
            var t = new MatchTracker(() => _now);
            Assert.True(t.MayBeInMatch);
            var seenStart = false;
            foreach (var (kind, guid, on) in evening[from..])
            {
                seenStart |= kind is Kind.MatchCreated or Kind.MatchInitialized;
                t.On(new(kind, guid));
                if (on) Assert.True(t.MayBeInMatch, $"from {from}, {kind} '{guid}'");
                else if (seenStart) Assert.False(t.MayBeInMatch, $"from {from}, {kind} '{guid}' keeps it on");
            }
        }
    }

    /// <summary>The end of the match just left is heard twice, the second time when the next private match is at "Choose team".</summary>
    [Fact]
    public void The_end_of_the_last_match_heard_again_does_not_end_the_next_one()
    {
        Start("a");
        Destroyed("a");
        _t.On(new(Kind.MatchCreated, ""));
        Destroyed("a");
        Assert.True(_t.MayBeInMatch);
    }
}
