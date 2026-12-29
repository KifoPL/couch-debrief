using System.Globalization;
using System.Text.Json.Nodes;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The goals against, one by one (issue #99): what the analyzer keeps, what John says, and when the list shows.</summary>
public class ConcededTests
{
    internal static ConcededMoment At(int t, int y, int dist, int boost, bool last, int? mate, bool known = true) => new(t, new(t, y, dist, boost, last, mate), known);
    internal static readonly ConcededMoment[] Four =
        [At(41, -620, 4720, 8, true, 2410), At(133, 3120, 8310, 62, false, -3900), At(214, -4900, 540, 12, true, -2300), At(297, -2600, 2700, 0, false, -4000, known: false)];

    internal static RocketLeagueMetrics Game(string score, ConcededMoment[]? moments, int teamSize = 2, DateTime? at = null)
    {
        var win = score[0] > score[2];
        return GoalFixture.Game(at ?? new(2026, 12, 17, 20, 23, 0), win, win ? 1 : 5, teamSize: teamSize) with
        {
            Score = score, ConcededMoments = moments, Conceded = [.. (moments ?? []).Select(m => m.Where).OfType<ConcededGoal>()],
        };
    }

    // ---- The analyzer ----

    /// <summary>A 2v2 with everyone on the pitch, me at (0, -2000) and my teammate at midfield.</summary>
    static FakeReplay Start(bool boost = false)
    {
        var r = new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Player(3, "a", 1).Player(4, "b", 1)
            .Ball(0, 1000, z: 17).Car(1, 0, -2000).Car(2, 0, 0).Car(3, 0, 4000).Car(4, 500, 4000);
        if (boost) r.Boost(1, 255);
        return r.Frame(0, delta: 0).Ball(0, 1100, z: 17).Frame(0.1);
    }

    static RocketLeagueMetrics Read(FakeReplay r) => ReplayAnalyzer.Analyze(r.Build(), "x", FakeReplay.Me)!;

    [Theory, InlineData(255, 100), InlineData(0, 0)]
    public void A_goal_with_my_car_and_a_boost_reading_keeps_both(int amount, int boost)
    {
        var g = Read(new FakeReplay().Player(1, "me", 0).Player(2, "mate", 0).Ball(0, 1000, z: 17).Car(1, 0, -2000).Car(2, 0, 0).Boost(1, amount)
            .Frame(0, delta: 0).Goal(1).Frame(65));
        var where = new ConcededGoal(65, -2000, 3120, boost, true, 0);
        Assert.Equal([where], g.Conceded);
        Assert.Equal([new ConcededMoment(65, where, BoostKnown: true, StartFrame: 1)], g.ConcededMoments!);
    }

    [Fact]
    public void Without_a_boost_reading_the_boost_is_unknown_and_the_old_list_still_says_0()
    {
        var g = Read(Start().Goal(1).Frame(1));
        Assert.Equal(0, Assert.Single(g.Conceded).MyBoost);
        Assert.False(Assert.Single(g.ConcededMoments!).BoostKnown);
        // a new car's boost has no reading yet; the last car's 100 is not it
        g = Read(Start(boost: true).Gone(1).Frame(1).Respawn(1).Car(1, 0, -4000).Goal(1).Frame(5));
        Assert.Equal(100, Assert.Single(g.Conceded).MyBoost);
        Assert.False(Assert.Single(g.ConcededMoments!).BoostKnown);
    }

    [Fact]
    public void A_goal_while_my_car_is_gone_is_a_moment_without_a_place_and_not_in_the_old_list()
    {
        var g = Read(Start().Gone(1).Frame(1).Goal(1).Frame(2));
        Assert.Empty(g.Conceded);
        Assert.Equal([new ConcededMoment(2, null, BoostKnown: false, StartFrame: 0)], g.ConcededMoments!);
    }

    /// <summary>Only my own car, gone, within the respawn time; the attribute comes in two shapes.</summary>
    [Theory]
    [InlineData(1, false, 3.5, true)]
    [InlineData(1, true, 3.5, true)]
    [InlineData(1, false, 4.5, false)] // gone for longer than a respawn takes: something else
    [InlineData(2, false, 3.5, false)] // my teammate's car, mine left for another reason
    public void Demolished_needs_my_own_car_and_a_goal_right_after(int victim, bool extended, double goalAt, bool demolished)
    {
        var g = Read(Start().Demolish(victim, by: 3, extended).Frame(1).Gone(1).Frame(1.1).Goal(1).Frame(goalAt));
        Assert.Equal([new ConcededMoment((int)Math.Round(goalAt), null, false, demolished, StartFrame: 0)], g.ConcededMoments!);
    }

    [Fact]
    public void A_demolished_car_the_replay_still_lists_is_not_a_place_to_stand()
    {
        var g = Read(Start(boost: true).Demolish(1, by: 3, detach: false).Frame(1).Goal(1).Frame(2));
        Assert.Single(g.Conceded); // the script's list keeps it
        Assert.Equal((null, true), (g.ConcededMoments![0].Where, g.ConcededMoments[0].Demolished));
    }

    [Fact]
    public void Back_on_the_pitch_is_not_demolished_and_a_repeated_attribute_is_no_new_demolition()
    {
        var g = Read(Start().Demolish(1, by: 3).Frame(1).Gone(1).Frame(1.1).Respawn(1).Car(1, 0, -4000).Frame(3.8).Goal(1).Frame(3.9)); // within the 3 s
        Assert.NotNull(Assert.Single(g.ConcededMoments!).Where);
        g = Read(Start().Demolish(1, by: 3).Frame(1).RepeatDemolish().Frame(4).Gone(1).Frame(4.1).Goal(1).Frame(5));
        Assert.False(Assert.Single(g.ConcededMoments!).Demolished);
    }

    /// <summary>The report can sit on the attacker's car, which lives on, while my new car gets the old one's actor id.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_second_demolition_by_the_same_car_counts(bool goneInTheSameFrame)
    {
        var r = Start().Demolish(1, by: 3, on: 3);
        if (!goneInTheSameFrame) r.Frame(1);
        r.Gone(1).Frame(1.1).Respawn(1).Car(1, 0, -4000).Frame(4.1).Demolish(1, by: 3, on: 3).Frame(20).Gone(1).Frame(20.1).Goal(1).Frame(21);
        Assert.True(Assert.Single(Read(r).ConcededMoments!).Demolished);
    }

    /// <summary>A keyframe sends the living cars and their old demolition again: that is no new one, not even with my new car under the old id.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void A_keyframe_after_the_respawn_is_no_new_demolition(bool onThePitch)
    {
        var r = Start().Demolish(1, by: 3, on: 3).Frame(1).Gone(1).Frame(1.1).Respawn(1).Car(1, 0, -4000).Frame(4.1)
            .Respawn(1).Respawn(3).RepeatDemolish().Frame(10);
        if (!onThePitch) r.Gone(1).Frame(10.1);
        var m = Assert.Single(Read(r.Goal(1).Frame(11)).ConcededMoments!);
        Assert.Equal((onThePitch, false), (m.Where is not null, m.Demolished));
    }

    [Fact]
    public void Only_goals_known_to_be_against_are_moments()
    {
        var g = Read(Start().Goal(0).Frame(1).Goal(null).Frame(5).Goal(1).Frame(9));
        Assert.Equal([5, 9], g.Conceded.Select(c => c.TimeSeconds)); // as rl_analyze.py counts them
        Assert.Equal([9], g.ConcededMoments!.Select(m => m.TimeSeconds));
    }

    /// <summary>The attribute may sit on the car that did it: what counts is whose car is the victim.</summary>
    [Theory, InlineData(1, true), InlineData(2, false)]
    public void A_demolition_noted_on_the_other_car_is_mine_only_when_I_am_the_victim(int victim, bool demolished)
    {
        var g = Read(Start().Demolish(victim, by: 3, on: 3).Frame(1).Gone(1).Frame(1.1).Goal(1).Frame(2));
        Assert.Equal(demolished, Assert.Single(g.ConcededMoments!).Demolished);
        // and my own hit on someone else, noted on my car, never is
        g = Read(Start().Demolish(3, by: 1, on: 1).Frame(1).Gone(1).Frame(1.1).Goal(1).Frame(2));
        Assert.False(Assert.Single(g.ConcededMoments!).Demolished);
    }

    /// <summary>My new car has the old one's actor id and is on the pitch before the respawn time is over: I am not gone.</summary>
    [Fact]
    public void A_new_car_with_the_old_id_within_the_respawn_time_is_a_place_to_stand()
    {
        var g = Read(Start().Demolish(1, by: 3).Frame(1).Gone(1).Frame(1.1).Respawn(1).Car(1, 0, -4000).Frame(3.8).Goal(1).Frame(3.9));
        Assert.Equal((-4000, false), (Assert.Single(g.ConcededMoments!).Where?.MyY, g.ConcededMoments![0].Demolished));
    }

    /// <summary>
    /// The replay may drop the car in the frame that reports the demolition, or before it. Gone at the goal I was demolished;
    /// back in a new car with the old id within the respawn time I am not.
    /// </summary>
    [Theory]
    [InlineData(0, 1, false), InlineData(0, 1, true)]   // the report first, on my own car
    [InlineData(1, 1, false), InlineData(1, 1, true)]   // both in one frame, with the car's last position, on my own car
    [InlineData(1, 3, false), InlineData(1, 3, true)]   // both in one frame, on the car that did it
    [InlineData(2, 3, false), InlineData(2, 3, true)]   // the car goes first, so only the other car can carry the report
    [InlineData(3, 1, false), InlineData(3, 1, true)]   // the car loses me a frame before the report
    public void The_order_of_the_demolition_and_the_deletion_does_not_matter(int order, int on, bool back)
    {
        var r = Start();
        if (order == 0) r.Demolish(1, by: 3, on: on).Frame(1).Gone(1).Frame(1.1);
        if (order == 1) r.Car(1, 0, -2000).Demolish(1, by: 3, on: on).Gone(1).Frame(1.1);
        if (order == 2) r.Detach(1).Frame(0.9).Gone(1).Frame(1).Demolish(1, by: 3, on: on, detach: false).Frame(1.1);
        if (order == 3) r.Detach(1).Frame(0.9).Demolish(1, by: 3, on: on, detach: false).Frame(1).Gone(1).Frame(1.1);
        if (back) r.Respawn(1).Car(1, 0, -4000).Frame(3.8);
        var m = Assert.Single(Read(r.Goal(1).Frame(3.9)).ConcededMoments!);
        Assert.Equal((back ? -4000 : null, !back), (m.Where?.MyY, m.Demolished));
        Assert.Equal(!back, ConcededNotes.Line(m, 2) == "You had just been demolished.");
    }

    /// <summary>I leave the match: my car loses me and goes, with no demolition.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Leaving_the_match_is_not_a_demolition(bool sameFrame)
    {
        var r = Start().Detach(1);
        if (!sameFrame) r.Frame(1);
        var m = Assert.Single(Read(r.Gone(1).Frame(1.1).Goal(1).Frame(2)).ConcededMoments!);
        Assert.Equal("Your car wasn't on the pitch.", ConcededNotes.Line(m, 2));
    }

    /// <summary>A car gets the actor id of one that is gone, and is demolished: only its own player counts, not the id's last one.</summary>
    [Theory]
    [InlineData(1, 3, false)]    // my old id, an opponent's car
    [InlineData(1, null, false)] // my old id, a car the replay never gave a player
    [InlineData(3, 1, true)]     // an opponent's old id, my car
    public void A_demolition_on_a_reused_id_is_the_new_drivers(int oldId, int? driver, bool demolished)
    {
        var m = Assert.Single(Read(Start().Detach(1).Detach(3).Frame(0.5).Gone(1).Gone(3).Frame(1).NewCar(oldId, driver).Frame(1.5)
            .Demolish(oldId, by: 2).Frame(2).Gone(oldId).Frame(2.1).Goal(1).Frame(3)).ConcededMoments!);
        Assert.Equal((null, demolished), (m.Where, m.Demolished));
    }

    /// <summary>On orange the pitch is mirrored; the goal comes in overtime, whose time runs on.</summary>
    [Fact]
    public void An_overtime_goal_on_orange_in_3v3_has_the_deepest_teammate_and_the_time_into_the_replay()
    {
        var g = Read(new FakeReplay(3).Player(1, "me", 1).Player(2, "m2", 1).Player(3, "m3", 1).Player(4, "a", 0)
            .Ball(0, 0).Car(1, 0, 3000).Car(2, 0, 2500).Car(3, 0, -4000).Car(4, 0, 1000).Boost(1, 51).Frame(12, delta: 0)
            .Ball(0, 100).Frame(200).Ball(0, 0).Frame(320).Ball(0, 3000).Frame(330).Goal(0).Frame(384.2));
        var m = Assert.Single(g.ConcededMoments!);
        Assert.Equal(new ConcededGoal(372, -3000, 2120, 20, true, -2500), m.Where);
        Assert.Equal("6:12", ConcededNotes.Time(m));
        Assert.Equal("You were last back, in your own third with 20 boost. Your deepest teammate was in your own third too, ahead of you.", ConcededNotes.Line(m, 3));
    }

    // ---- John's lines ----

    public static TheoryData<ConcededMoment, int, string> Lines => new()
    {
        { Four[0], 2, "You were last back, in midfield with 8 boost. Your teammate was in their third." },
        { At(1, -2600, 2700, 40, false, -4000), 2, "You were in your own third with 40 boost. Your teammate was in your own third too, behind you." },
        { Four[2], 2, "You were last back, in your goalmouth with 12 boost. Your teammate was in your own third too, ahead of you." },
        { At(1, 0, 5120, 20, false, 0), 2, "You were in midfield with 20 boost. Your teammate was in midfield too, level with you." },
        { At(1, -2600, 2700, 0, false, 0, known: false), 2, "You were in your own third. Your teammate was in midfield." },
        { At(1, -4700, 610, 74, false, null), 1, "You were in your goalmouth with 74 boost." },
        { At(1, 0, 5120, 0, false, null), 1, "You were in midfield with no boost." },
        { At(1, 0, 5120, 99, false, null), 2, "You were in midfield with full boost." }, // my teammate had no car
        { At(1, 900, 6100, 15, false, -4600), 3, "You were in midfield with 15 boost. Your deepest teammate was in your own third." },
        { new(1, null, false, Demolished: true), 2, "You had just been demolished." },
        { new(1, null, false), 2, "Your car wasn't on the pitch." },
    };

    [Theory, MemberData(nameof(Lines))]
    public void Every_line_is_the_plain_facts(ConcededMoment moment, int teamSize, string line) => Assert.Equal(line, ConcededNotes.Line(moment, teamSize));

    [Fact]
    public void Times_and_lines_read_the_same_on_a_Polish_machine()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new("pl-PL");
        try
        {
            var rows = new ReplayEntry("20:30", "x") { Game = Game("1-4", Four) }.ConcededRows;
            Assert.Equal(["0:41", "2:13", "3:34", "4:57"], rows.Select(r => r.Time));
            Assert.All(rows, r => Assert.DoesNotMatch(@"\d,\d", r.Line));
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    // ---- On the card and under John ----

    static MainViewModel Vm(Func<RocketLeagueMetrics> game) => new(new Settings())
    {
        History = GameHistory.InMemory(), Clock = () => GoalFixture.Now, GameRunning = true, Analyze = (_, _) => Task.FromResult<RocketLeagueMetrics?>(game()),
    };

    [Fact]
    public async Task A_1_4_loss_lists_four_goals_without_an_AI_key()
    {
        var vm = Vm(() => Game("1-4", Four));
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        await vm.OnReplaySaved("a");
        var e = vm.Latest!;
        Assert.Equal(TakeState.NoKey, e.TakeState);
        Assert.Equal(Four.Select(m => (ConcededNotes.Time(m), ConcededNotes.Line(m, 2), false)), e.ConcededRows.Select(r => (r.Time, r.Line, r.CanShow)));
        Assert.Equal(("4 goals against", "", "", false), (e.ConcededLabel, e.ConcededNote, e.ConcededMissing, e.ConcededOpen));
        Assert.Equal((true, true, false, "See the 4 goals against"), (vm.HeroHasConceded, vm.HeroHasLinks, vm.HeroCanShare, vm.HeroConceded));
        Assert.Superset(new HashSet<string?> { nameof(vm.HeroHasConceded), nameof(vm.HeroConceded), nameof(vm.HeroHasLinks) }, told.ToHashSet());

        ReplayEntry? shown = null;
        vm.ConcededShown += x => shown = x;
        vm.SeeConcededCommand.Execute(null);
        Assert.True(e.ConcededOpen);
        Assert.Same(e, shown);
    }

    [Theory]
    [InlineData("2-0", 0, "", "No goals against.", "")]
    [InlineData("1-3", 0, "", "3 goals against, but this replay doesn't say where you were.", "")]
    [InlineData("0-1", 0, "", "1 goal against, but this replay doesn't say where you were.", "")]
    [InlineData("0-1", 1, "See the goal against", "", "")]
    [InlineData("1-4", 3, "See the 4 goals against", "", "No data on the other goal.")]
    [InlineData("1-4", 2, "See the 4 goals against", "", "No data on the other 2 goals.")]
    public async Task The_card_says_what_the_replay_holds(string score, int rows, string link, string note, string missing)
    {
        var vm = Vm(() => Game(score, Four[..rows]));
        await vm.OnReplaySaved("a");
        var e = vm.Latest!;
        Assert.Equal((rows, link, note, missing), (e.ConcededRows.Count, vm.HeroConceded, e.ConcededNote, e.ConcededMissing));
        Assert.Equal((rows > 0, rows > 0), (e.HasConceded, vm.HeroHasLinks));
    }

    [Fact]
    public async Task A_duplicate_save_shows_no_goals()
    {
        var n = 0;
        var vm = Vm(() => Game("1-4", Four) with { File = $"{n++}.replay" });
        await vm.OnReplaySaved("a");
        await vm.OnReplaySaved("b");
        var dupe = vm.Replays.Single(r => r.Duplicate);
        Assert.Empty(dupe.ConcededRows);
        Assert.Equal((false, ""), (dupe.HasConceded, dupe.ConcededNote));
    }

    /// <summary>The app restarted while Rocket League ran: the session's games come back from the history with their lists.</summary>
    [Fact]
    public void A_session_picked_up_again_has_its_lists()
    {
        var history = GameHistory.InMemory();
        history.Add(Game("1-4", Four, at: GoalFixture.Now.AddMinutes(-7)), DateTime.UtcNow);
        var vm = new MainViewModel(new Settings())
        {
            History = history, Clock = () => GoalFixture.Now,
            GameStartedAt = () => GoalFixture.Now.AddMinutes(-41),
        };
        vm.GameRunning = true;
        Assert.Equal(4, Assert.Single(vm.Replays).ConcededRows.Count);
        Assert.Equal("See the 4 goals against", vm.HeroConceded);
    }

    [Fact]
    public async Task The_session_summary_takes_the_link_away()
    {
        var vm = Vm(() => Game("1-4", Four));
        await vm.OnReplaySaved("a");
        Assert.True(vm.HeroHasConceded);
        vm.GameRunning = false;
        Assert.True(vm.HeroSession);
        Assert.Equal((false, ""), (vm.HeroHasConceded, vm.HeroConceded));
        Assert.True(vm.Replays[0].HasConceded); // the card keeps its list
    }

    /// <summary>The old list also holds goals without a team, whoever scored: a game won 2-0 has no goals against.</summary>
    [Theory]
    [InlineData("2-0", 2, 0, "No goals against.")]
    [InlineData("3-1", 2, 0, "1 goal against, but this replay doesn't say where you were.")]
    [InlineData("1-2", 2, 2, "")] // as many as the score: the list is good
    public void An_old_game_never_counts_more_goals_against_than_its_score(string score, int listed, int rows, string note)
    {
        var e = new ReplayEntry("20:30", "x") { Game = Game(score, Four[..listed]) with { ConcededMoments = null } };
        Assert.Equal((rows, note), (e.ConcededRows.Count, e.ConcededNote));
    }

    /// <summary>A history.json written before ConcededMoments existed: the games load and show what Conceded holds, boost 0 as unknown.</summary>
    [Fact]
    public void A_history_from_before_this_loads_and_shows_the_old_list()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var saved = GameHistory.Load("me", path);
            saved.Add(Game("1-5", [.. Four, new(300, null, false, true)]), DateTime.UtcNow);
            saved.Save();
            Assert.Equal(5, Assert.Single(GameHistory.Load("me", path).AllGames()).ConcededMoments!.Count); // the new shape survives a restart

            var json = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.True(json["Games"]![0]!["Game"]!.AsObject().Remove("ConcededMoments"));
            File.WriteAllText(path, json.ToJsonString());

            var old = Assert.Single(GameHistory.Load("me", path).AllGames());
            Assert.Null(old.ConcededMoments);
            var e = new ReplayEntry("20:30", "x") { Game = old };
            Assert.Equal(4, e.ConcededRows.Count);
            Assert.Equal("You were in your own third. Your teammate was in your own third too, behind you.", e.ConcededRows[3].Line);
            Assert.Equal("No data on the other goal.", e.ConcededMissing);
        }
        finally { File.Delete(path); }
    }
}
