using System.Text.Json;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>Issue 101: the coach hears about the team's spacing and rotation only in a game where it was far from usual.</summary>
public class SpacingRotationTests
{
    static readonly DateTime At = new(2026, 12, 17, 20, 24, 0);

    // ---- the analyzer ----

    /// <summary>Half-second frames; <paramref name="each"/> moves the cars and the ball.</summary>
    static double Run(FakeReplay r, double from, double seconds, Action<int> each)
    {
        for (var i = 1; i <= seconds * 2; i++) { each(i); r.Frame(from + i * 0.5, 0.5); }
        return from + seconds;
    }

    static FakeReplay Team(int size)
    {
        var r = new FakeReplay(size).Player(1, "me", 0);
        for (var n = 2; n <= size; n++) r.Player(n, "mate" + n, 0);
        return r.Player(9, "opp", 1).Car(9, 0, 4500).Ball(0, 0).Frame(0, delta: 0);
    }

    static IReadOnlyDictionary<string, double> Me(FakeReplay r) => ReplayAnalyzer.Analyze(r.Build(), "f", FakeReplay.Me)!.Players["me"];

    [Fact]
    public void Time_after_a_goal_does_not_count()
    {
        var r = Team(2);
        // 80 s of play, 10 car lengths apart, a quarter of it with both ahead of the ball
        var t = Run(r, 0, 80, i => { var y = i % 4 == 0 ? 1500 : -1500; r.Ball(0, 500).Car(1, -1500, y).Car(2, -320, y); });
        r.Goal(1).Frame(t += 0.5, 0.5);
        // then the ball lies in our net and both of us are "ahead" of it, side by side
        Run(r, t, 20, i => r.Ball(0, -5200).Car(1, -1500, -1500).Car(2, -1300, -1500));

        var me = Me(r);
        Assert.Equal((10, 25), (me[Baseline.TeamDistance], me[Baseline.TeamAhead]));
    }

    [Fact]
    public void In_3v3_the_nearest_teammate_counts_and_one_player_back_is_not_the_whole_team_ahead()
    {
        var r = Team(3);
        Run(r, 0, 80, i => r.Ball(0, 500).Car(1, -1500, 1500).Car(2, -320, 1500).Car(3, 3000, i % 2 == 0 ? 1500 : -1500));
        var me = Me(r);
        Assert.Equal((10, 50), (me[Baseline.TeamDistance], me[Baseline.TeamAhead]));
    }

    [Fact]
    public void Time_without_the_whole_team_does_not_count_and_neither_do_1v1_or_a_few_seconds()
    {
        var missing = new FakeReplay(3).Player(1, "me", 0).Player(2, "mate2", 0).Player(9, "opp", 1).Car(9, 0, 4500).Ball(0, 0).Frame(0, delta: 0);
        Run(missing, 0, 80, i => missing.Ball(0, 500).Car(1, -1500, -1500).Car(2, -320, -1500));
        var solo = Team(1);
        Run(solo, 0, 80, i => solo.Ball(0, 500).Car(1, -1500, 1500));
        var brief = Team(2);
        Run(brief, 0, 30, i => brief.Ball(0, 500).Car(1, -1500, -1500).Car(2, -320, -1500));
        Assert.All([missing, solo, brief], r => Assert.DoesNotContain(Me(r).Keys, k => k is Baseline.TeamDistance or Baseline.TeamAhead));
    }

    // ---- what is unusual, and the prompt ----

    static RocketLeagueMetrics Game(DateTime at, double? cars, double? ahead, bool win = false, int teamSize = 2, double dc = 2, double mateMinutes = 5)
    {
        var g = DashboardFixture.Game(at, win, dc: dc, teamSize: teamSize, mateMinutes: mateMinutes);
        var me = new Dictionary<string, double>(g.Players["me"]);
        if (cars is { } c) me[Baseline.TeamDistance] = c;
        if (ahead is { } a) me[Baseline.TeamAhead] = a;
        return g with { Players = new Dictionary<string, IReadOnlyDictionary<string, double>>(g.Players) { ["me"] = me } };
    }

    static List<RocketLeagueMetrics> Past(int n, double? cars = 26, double? ahead = 16, bool win = false, int teamSize = 2) =>
        [.. Enumerable.Range(1, n).Select(i => Game(At.AddDays(-i), cars, ahead, win, teamSize))];

    static (string System, JsonElement User) Prompt(RocketLeagueMetrics game, List<RocketLeagueMetrics> past)
    {
        var (system, user) = CoachPrompt.Build(game, "John", usual: Baseline.Compare(game, past));
        return (system, JsonDocument.Parse(user).RootElement);
    }

    [Theory]
    [InlineData(2, 14, 16, 26, 16, Baseline.TeamDistance)] // close together
    [InlineData(2, 36, 16, 26, 16, Baseline.TeamDistance)] // far apart
    [InlineData(2, 26, 38, 26, 16, Baseline.TeamAhead)]
    [InlineData(2, 19, 38, 26, 16, Baseline.TeamAhead)]    // both unusual: only the one further off
    [InlineData(3, 21, 24, 21, 6, Baseline.TeamAhead)]
    [InlineData(2, 22, 24, 26, 16, null)]                  // ordinary swings
    [InlineData(3, 21, 12, 21, 6, null)]                   // twice a small number is still a small number
    public void Only_a_game_far_from_usual_tells_the_coach(int teamSize, double cars, double ahead, double usualCars, double usualAhead, string? noticed)
    {
        var (system, user) = Prompt(Game(At, cars, ahead, teamSize: teamSize), Past(6, usualCars, usualAhead, teamSize: teamSize));
        Assert.Equal(noticed, user.TryGetProperty("noticed", out var n) ? n.GetString() : null);
        Assert.Equal(noticed is null ? 0 : 2, user.EnumerateObject().Count(p => p.Name.EndsWith(Baseline.TeamAhead) || p.Name.EndsWith(Baseline.TeamDistance)));
        Assert.Equal(noticed is not null, system.Contains("how the team lined up"));
        if (noticed is not null)
        {
            var (now, usual) = noticed == Baseline.TeamAhead ? (ahead, usualAhead) : (cars, usualCars);
            Assert.Equal((now, usual), (user.GetProperty(noticed).GetDouble(), user.GetProperty("usual_" + noticed).GetDouble()));
        }
        Assert.DoesNotContain('"', system);
    }

    [Fact]
    public void A_normal_game_gets_the_same_prompt_as_a_game_without_the_numbers()
    {
        var normal = Game(At, 27, 17);
        var without = Game(At, null, null);
        Assert.Equal(CoachPrompt.Build(without, "John", usual: Baseline.Compare(without, Past(8))),
            CoachPrompt.Build(normal, "John", usual: Baseline.Compare(normal, Past(8))));
    }

    [Fact]
    public void Older_games_without_the_numbers_are_not_read_as_zero()
    {
        Assert.Null(Baseline.Compare(Game(At, 14, 38), Past(20, null, null)).Team);
        Assert.Null(Baseline.Compare(Game(At, 14, 38), Past(4)).Team);                      // four are too few to know the usual
        Assert.Null(Baseline.Compare(Game(At, 14, 38), Past(8, win: true)).Team);           // a loss is measured against losses
        Assert.Null(Baseline.Compare(Game(At, 14, 38), Past(8, teamSize: 3)).Team);         // and 2v2 against 2v2
        var mixed = Past(5).Concat(Past(20, null, null).Select(g => g with { File = "old" + g.File })).ToList();
        Assert.Equal(26, Baseline.Compare(Game(At, 14, 16), mixed).Team!.Usual, 6);
    }

    [Fact]
    public void It_never_changes_the_call_and_stays_out_of_a_loss_on_the_teammate()
    {
        var odd = Game(At, 14, 16, dc: 6);
        var plain = Game(At, null, null, dc: 6);
        var (oddVs, plainVs) = (Baseline.Compare(odd, Past(8)), Baseline.Compare(plain, Past(8)));
        Assert.Equal(GameCall.For(plain, plainVs), GameCall.For(odd, oddVs));
        Assert.Equal(GameCall.For(plain, plainVs).Line(plainVs), GameCall.For(odd, oddVs).Line(oddVs));
        Assert.Contains("The advice stays about fix", Prompt(odd, Past(8)).System);

        Assert.False(Prompt(Game(At, 14, 38, mateMinutes: 1.2), Past(8)).User.TryGetProperty("noticed", out _));
    }
}
