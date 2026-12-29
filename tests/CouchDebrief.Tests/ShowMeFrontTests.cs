using CouchDebrief.RocketLeague;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;

namespace CouchDebrief.Tests;

/// <summary>"Show me" brings Rocket League to the front, so the goal is seen: when, and when never.</summary>
public sealed class ShowMeFrontTests
{
    /// <summary>The game, its window and the clock. Every step lands in the log.</summary>
    sealed class Rig : IGameWindow
    {
        public readonly List<string> Log = [];
        public readonly MatchTracker Matches = new();
        public readonly ReplayOpener Opener;
        public InFront Front { get; set; } = InFront.App;
        /// <summary>What each wait for the window does; the argument counts them.</summary>
        public Action<int> OnCheck = _ => { };
        public int Checks;
        public readonly TaskCompletionSource GivesUp = new();

        public Rig()
        {
            Matches.Connected(justStarted: true);
            Opener = new((command, _) => { Log.Add(command); return Task.FromResult(true); }, Matches,
                wait => { if (wait == ReplayOpener.OpenTimeout) return GivesUp.Task; OnCheck(++Checks); return Task.CompletedTask; }, this);
        }

        public void Bring() => Log.Add("front");
        public void Say(Kind kind, string guid, string? file = null)
        {
            StatsApiEvent news = new(kind, guid, FileName: file);
            Matches.On(news);
            Opener.On(news);
        }
        public void Begin(string guid) { Say(Kind.MatchInitialized, guid); Say(Kind.MatchCreated, guid); }
        public Task<OpenedReplay> Click(string? match = "r") => Opener.OpenAsync("x.replay", 1, match);
    }

    [Fact]
    public async Task The_game_comes_to_the_front_once_the_replay_opened_and_the_jump_waits_for_it()
    {
        var rig = new Rig();
        rig.OnCheck = n => { if (n == 4) { rig.Log.Add("there"); rig.Front = InFront.Game; } };
        var opening = rig.Click();
        Assert.Equal(["LoadReplay"], rig.Log);
        rig.Say(Kind.ReplayCreated, "", "x");
        Assert.Equal(["LoadReplay", "front"], rig.Log);
        rig.Begin("r");
        Assert.Equal(OpenedReplay.Opened, await opening);
        Assert.Equal(["LoadReplay", "front", "there", "SeekReplay"], rig.Log);
    }

    [Fact]
    public async Task A_window_that_never_comes_does_not_hold_the_jump()
    {
        var rig = new Rig();
        var opening = rig.Click();
        rig.Say(Kind.ReplayCreated, "", "x");
        rig.Begin("r");
        Assert.Equal(OpenedReplay.Behind, await opening);
        Assert.Equal(["LoadReplay", "front", "SeekReplay"], rig.Log);
        Assert.Equal(ReplayOpener.FrontTimeout / ReplayOpener.FrontCheck, rig.Checks);
    }

    /// <summary>What can happen in the wait for the window: a match by itself or over the replay, or another replay the player opened.</summary>
    [Theory, InlineData("match"), InlineData("next match"), InlineData("another replay"), InlineData("left")]
    public async Task Nothing_is_sent_when_something_else_starts_in_the_wait(string what)
    {
        var rig = new Rig();
        rig.OnCheck = n =>
        {
            if (n != 2) return;
            if (what == "match") rig.Begin("live");
            else if (what == "next match") rig.Say(Kind.MatchDestroyed, "live");
            else rig.Say(Kind.MatchDestroyed, "r");
            if (what == "another replay") { rig.Say(Kind.ReplayCreated, "", "y"); rig.Begin("other"); }
        };
        var opening = rig.Click();
        rig.Say(Kind.ReplayCreated, "", "x");
        rig.Begin("r");
        Assert.Equal(OpenedReplay.InMatch, await opening);
        Assert.Equal(["LoadReplay", "front"], rig.Log);
        Assert.Equal(2, rig.Checks);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_load_that_fails_leaves_the_player_in_the_app(bool lost)
    {
        var rig = new Rig();
        var opening = rig.Click();
        rig.Say(Kind.ReplayCreated, "", "another one");
        if (lost) rig.Opener.Lost(); else rig.GivesUp.SetResult();
        Assert.Equal(OpenedReplay.Failed, await opening);
        rig.Say(Kind.ReplayCreated, "", "x"); // too late: the row said it failed
        Assert.Equal(["LoadReplay"], rig.Log);
    }

    /// <summary>The player is in a third program by the time the replay opens, or in the game already.</summary>
    [Theory, InlineData(InFront.Other, OpenedReplay.Behind), InlineData(InFront.Game, OpenedReplay.Opened)]
    public async Task The_front_is_taken_only_from_the_app_itself(InFront front, OpenedReplay opened)
    {
        var rig = new Rig { Front = front };
        var opening = rig.Click();
        rig.Say(Kind.ReplayCreated, "", "x");
        rig.Begin("r");
        Assert.Equal(opened, await opening);
        Assert.Equal(["LoadReplay", "SeekReplay"], rig.Log);
        Assert.Equal(0, rig.Checks);
    }

    [Fact]
    public async Task Without_a_click_or_in_a_match_the_front_is_left_alone()
    {
        var rig = new Rig();
        rig.Say(Kind.ReplayCreated, "", "x"); // opened by hand in the game
        rig.Begin("r");
        rig.Say(Kind.MatchDestroyed, "r");
        var opening = rig.Click();
        rig.Begin("live");
        rig.Say(Kind.ReplayCreated, "", "x");
        Assert.Equal(OpenedReplay.InMatch, await opening);
        Assert.Equal(["LoadReplay"], rig.Log);
    }

    /// <summary>It plays from its start then, which is worth seeing too.</summary>
    [Fact]
    public async Task A_file_that_does_not_name_its_match_comes_to_the_front_too()
    {
        var rig = new Rig();
        var opening = rig.Click(match: null);
        rig.Say(Kind.ReplayCreated, "", "x");
        rig.Begin("r");
        Assert.Equal(OpenedReplay.AtStart, await opening);
        Assert.Equal(["LoadReplay", "front"], rig.Log);
    }
}
