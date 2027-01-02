using System.Globalization;
using System.Text.Json;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary>Where the coached player stood when the other team scored. Y is mirrored so the own goal is at -5120.</summary>
public sealed record ConcededGoal(int TimeSeconds, int MyY, int DistOwnGoal, int MyBoost, bool LastBack, int? MateY);

/// <summary>
/// One goal against, also when the coached player had no car on the pitch (<paramref name="Where"/> is null then).
/// <paramref name="BoostKnown"/>: <see cref="ConcededGoal.MyBoost"/> is 0 both for an empty tank and for no reading.
/// <paramref name="StartFrame"/>: where to start watching it, a frame of the replay file; null in games cached before this existed.
/// </summary>
public sealed record ConcededMoment(int TimeSeconds, ConcededGoal? Where, bool BoostKnown, bool Demolished = false, int? StartFrame = null);

public sealed record RocketLeagueMetrics : ReplayMetrics
{
    public required int? TeamSize { get; init; }
    public required int MyTeam { get; init; }
    public required IReadOnlyList<ConcededGoal> Conceded { get; init; }
    /// <summary>Every goal known to be against, also the ones <see cref="Conceded"/> leaves out; null in games cached before this existed.</summary>
    public IReadOnlyList<ConcededMoment>? ConcededMoments { get; init; }
    /// <summary>The match's id, the same as in the game's live events; null when the file has none and in games cached before this existed.</summary>
    public string? MatchGuid { get; init; }
    /// <summary>The match went to overtime; null in games read before this existed, until <see cref="GameHistory.RecountAsync"/> reads their replay again.</summary>
    public bool? Overtime { get; init; }
    /// <summary>
    /// How the numbers were counted. 0, as in games saved before this existed: with the time between a goal and the next kickoff.
    /// Raise <see cref="CurrentCounting"/> when a change makes saved numbers unfair to compare with new ones; see <see cref="GameHistory.RecountAsync"/>.
    /// </summary>
    public int Counting { get; init; }
    public const int CurrentCounting = 1;
}

/// <summary>
/// Per-player boost, positioning, double-commit, whiff and shot metrics from rrrocket's JSON.
/// A line-for-line port of rl-coach's rl_analyze.py: same thresholds, same accumulation order,
/// same rounding, so both produce the same numbers. Metric names are the script's JSON keys.
/// Time between a goal and the next kickoff is left out, which the script counted.
/// Whiffs are the exception: they have been tuned since the port (see the Whiff constants).
/// </summary>
public static class ReplayAnalyzer
{
    const double Supersonic = 2200;
    /// <summary>Half-field split into thirds: |y| &gt; 1707 is a defensive/offensive third.</summary>
    public const double Third = 5120 * 2 / 3.0 / 2;
    // double commit: you and a teammate both go for the same ball. Being near it together is not enough (a teammate
    // rotating past, both shadowing in net): both must drive at it at once, close in, and the ball must be played.
    const double DcDistance = 500;     // uu, both cars this close to the ball (about four car lengths)
    const double DcClosing = 500;      // uu/s, both closing on the ball at more than this in the same frame
    const double DcGap = 1.5;          // s, back within DcDistance sooner than this is the same play, counted once
    const double DcTouchBefore = 0.1;  // s, a ball touch from this long before the play started still counts
    // strict double commit: a double commit where both were also flat out at the ball, uu/s
    const double DcStrictClosing = 1000;
    // whiff: you go for the ball (drive at it, facing it or jumping/flipping) and pass close without anyone touching it
    const double WhiffStart = 300;     // uu, car-ball distance where an approach starts being watched
    const double WhiffClose = 220;     // uu, closest approach must get under this (contact is ~110-180)
    const double WhiffClosing = 400;   // uu/s, minimum closing speed toward the ball
    const double WhiffSettle = 0.5;    // s after closest approach with no touch -> whiff
    // The touch counter (PRI BallTouches) is missing from older replays and in most others arrives up to ~1 s
    // late, after WhiffSettle. So a touch is also read off the ball: its velocity jumps while the car is next to it.
    const double WhiffBallJump = 500;          // uu/s, velocity change between two ball updates that no bounce explains
    const double WhiffBallJumpBounce = 800;    // uu/s, the same next to the floor, ceiling or a wall: a bounce with spin can change it ~500
    const double WhiffJumpBefore = 0.25;       // s, ball jumps from this long before the closest approach count...
    const double WhiffJumpAfter = 0.35;        // s, ...to this long after it
    const double WhiffJumpNear = 260;          // uu, the car must be this close to the ball around the jump
    const double WhiffApproachCos = 0.6;       // cos of the angle between the car-ball relative velocity and the ball direction
    const double WhiffFacingCos = 0.6;         // cos of the angle between the car's nose and the ball, if it did not jump or flip
    const double WhiffDodgeBefore = 0.4;       // s, a flip started this long before the approach counts as going for it
    const double WhiffJumpPressBefore = 0.6;   // s, same for a jump
    const double WhiffIntentAfter = 0.2;       // s, a jump or flip up to this long after the closest approach still counts
    const double WhiffOpponentNear = 200;      // uu, an opponent this close at the closest approach makes it a challenge or bump
    const double WhiffDemoWindow = 0.6;        // s, no whiff when a demolition happened this close to the closest approach
    // missed save: the ball flies at your own goal and you jump or flip at it. Then a pass a little wider counts and the
    // approach angle does not matter (a shot crosses in front of you).
    const double WhiffSaveBallSpeed = 1000;    // uu/s, ball speed toward your own goal at the start of the approach
    const double WhiffSaveClose = 320;         // uu, closest approach for a missed save
    const double DribbleRel = 300;     // uu/s, car and ball moving together this closely = dribble, ignore
    // shot attempt: a touch in the attacking half that sends the ball at the goal mouth
    const double ShotEval = 0.15;      // s after the touch to read ball velocity
    const double ShotMinVy = 500;      // uu/s toward the opponent goal
    const double ShotMaxT = 3.0;       // s to reach the goal line
    const double ShotHalfW = 1300;     // uu, |x| at the goal line (goal half-width is ~893)

    // standing still: the car stays within a car length or so while the ball is in play, long enough to be away from the keyboard.
    // Longest seen from someone who kept playing: 12 s. After a goal nothing counts until the next kickoff is hit.
    const double IdleRadius = 150;     // uu
    const double IdleMin = 10;         // s, shorter stops are normal play

    const double RespawnTime = 3;      // s, a demolished car is off the pitch this long
    // spacing and rotation as the coach may quote them: only while the whole team is on the field, so demolished teammates and
    // leavers don't bend them. avg_mate_dist and pct_both_ahead keep the script's rule, where that time counts as distance 0.
    const double CarLength = 118;      // uu, the most common car (Octane)
    const double TeamMin = 60;         // s of that time needed to say anything about a game

    const double WatchBefore = 5;      // s, watching a goal against starts this long before it, at its kickoff at the earliest

    const string Ball = "Archetypes.Ball.Ball_Default", Car = "Archetypes.Car.Car_Default";

    readonly record struct Vec(double X, double Y, double Z)
    {
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double Dot(Vec o) => X * o.X + Y * o.Y + Z * o.Z;
        public Vec MirrorY(int sgn) => new(X, Y * sgn, Z);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    sealed class Pri { public string? Name; public int? TeamActor; public int Touches; }
    sealed class Whiff
    {
        public double T0, DMin, TMin, Y, NearOpp = double.MaxValue;
        public bool Approach, Facing, AtGoal;                       // at the start: moving at the ball, nose toward it, ball heading at own goal
        public readonly List<(double T, double D)> Dist = [];       // car-ball distance per frame while watched
    }
    readonly record struct Player(string Name, int Team, Vec Pos, Vec Vel, double Boost, int Sgn, Vec Nose);

    sealed class Acc
    {
        public int Team;
        public double T, Speed, Supersonic, Boost, ZeroBoost, FullBoost, DefThird, OffThird, AheadOfBall, Air, Ground,
            DistBall, LastMan, MateDist, BothAhead, TeamT, TeamDist, TeamAhead, BoostCollected, BoostUsed, Idle;
        public int DoubleCommits, DcDef, DcMid, DcOff, DcAhead, DcTied, DcBehind, DcKickoff, DcStrict, DcsDef, DcsBehind,
            Whiffs, WhiffDef, WhiffOff, ShotAttempts;
        // the play in progress: when it started and was last close, and what was true where it started
        public double DcStart = double.NegativeInfinity, DcLastNear = double.NegativeInfinity, DcStartY;
        public int DcStartDiff;
        public bool DcStartKickoff, DcCommitted, DcTouched, DcCounted, DcStrictCounted;
    }

    public static async Task<RocketLeagueMetrics?> AnalyzeAsync(string replayPath, string me, CancellationToken ct = default)
    {
        using var doc = await Rrrocket.ParseAsync(replayPath, ct: ct);
        return Analyze(doc.RootElement, Path.GetFileName(replayPath), me);
    }

    /// <summary>Returns null when <paramref name="me"/> (a <see cref="PlayerIdentity.Key"/>, e.g. a SteamID64) did not play in this replay.</summary>
    public static RocketLeagueMetrics? Analyze(JsonElement replay, string file, string me) => Analyze(replay, file, me, likeTheScript: false);

    /// <param name="likeTheScript">Count the time after a goal as play, as rl_analyze.py does: only to check the port against it.</param>
    internal static RocketLeagueMetrics? Analyze(JsonElement replay, string file, string me, bool likeTheScript)
    {
        var props = replay.GetProperty("properties");
        var objs = replay.GetProperty("objects").EnumerateArray().Select(o => o.GetString() ?? "").ToArray();
        var header = new OrderedDictionary<string, JsonElement>();
        if (props.TryGetProperty("PlayerStats", out var playerStats))
            foreach (var p in playerStats.EnumerateArray()) header[p.GetProperty("Name").GetString()!] = p;
        var epicIds = me.StartsWith("epic:", StringComparison.Ordinal) ? PlayerIdentity.EpicIds(replay) : null;
        var myName = header.FirstOrDefault(h => PlayerIdentity.Key(h.Value, epicIds) == me).Key;
        if (myName is null) return null;
        var teammates = (props.TryGetProperty("TeamSize", out var size) ? size.GetInt32() : 2) - 1;
        var goalFrames = new Dictionary<int, int?>();
        if (props.TryGetProperty("Goals", out var goals))
            foreach (var g in goals.EnumerateArray())
                goalFrames[g.GetProperty("frame").GetInt32()] = g.TryGetProperty("PlayerTeam", out var pt) ? pt.GetInt32() : null;

        // Ordered dictionaries where the script relies on Python's insertion order (first teammate, first PRI with a name).
        var kind = new Dictionary<int, string>();                 // actor id -> object name
        var teamOfTeamActor = new Dictionary<int, int>();         // team actor id -> 0/1
        var pri = new OrderedDictionary<int, Pri>();              // PRI actor -> name, team actor, touches
        var carPri = new Dictionary<int, int>();                  // car -> PRI
        var compCar = new Dictionary<int, int>();                 // boost component -> car
        var carState = new OrderedDictionary<int, (Vec? Pos, Vec Vel)>();
        (Vec? Pos, Vec Vel)? ball = null;
        var boost = new Dictionary<int, double>();                // PRI -> boost 0..100 (kept across car respawns)
        var boostCompVal = new OrderedDictionary<int, double>();

        var acc = new OrderedDictionary<string, Acc>();
        var scoredAgainst = new List<(double Time, int? Team, OrderedDictionary<string, (int? Team, Vec Pos, double Boost)> Snap, bool BoostKnown, bool Demolished, int StartFrame)>();
        bool live = false;
        double liveStart = 0, firstTime = 0, lastTouchAny = -1e9;
        int[] teamScore = [0, 0];
        var prevBoost = new Dictionary<string, double>();
        var lastTouch = new Dictionary<string, double>();         // name -> time of their last ball touch
        var whiffState = new Dictionary<string, Whiff>();         // name -> approach being watched
        var whiffCool = new Dictionary<string, double>();         // name -> time before which no new approach is watched
        var shotPending = new List<(double EvalTime, string Name, int Sgn)>();
        var players = new List<Player>();
        var carNose = new Dictionary<int, Vec>();                 // car -> unit forward vector, raw world coordinates
        var lastDodge = new Dictionary<string, double>();         // name -> time a flip last started
        var lastJump = new Dictionary<string, double>();          // name -> time a jump or double jump last started
        var demos = new List<double>();                           // times of demolitions
        var demolished = new HashSet<int>();                      // cars that reported a demolition without a victim we know
        var demosSeen = new HashSet<string>();                    // reports as sent: keyframes repeat them, a new one has other velocities
        // for ConcededMoments only, so the script's numbers above stay as they are
        var boostRead = new HashSet<int>();                       // boost components that reported a value
        var ownerOfCar = new Dictionary<int, int>();              // car -> its last PRI, kept after the car lost it or is gone
        (double Time, int Car)? myDemo = null;                    // my last demolition; -1 once a new car has that id
        string? matchGuid = null;
        var overtime = false;
        var frameTimes = new List<double>();
        var kickoffFrame = 0;                                     // the ball was put on the kickoff spot; right after a goal, the next frame
        var wasOnSpot = false;
        var ballJumps = new List<(double From, double To)>();     // ball updates between which its velocity jumped
        (double T, Vec Pos, Vec Vel)? prevBall = null;
        bool inPlay = false, awaitKickoff = false;                // unlike live, not during goal replays and kickoff countdowns
        double played = 0;
        var stoodAt = new Dictionary<string, (Vec Pos, double Since)>();
        void Moved(string name)
        {
            if (stoodAt.Remove(name, out var s) && played - s.Since >= IdleMin && acc.TryGetValue(name, out var a)) a.Idle += played - s.Since;
        }

        // An approach that ended without a counted touch is a whiff only if the player went for the ball, nothing hit it
        // while they were next to it, and it was not a challenge, bump or demo.
        bool IsWhiff(Whiff w, string name)
        {
            bool Recent(Dictionary<string, double> last, double before) =>
                last.TryGetValue(name, out var t) && t >= w.T0 - before && t <= w.TMin + WhiffIntentAfter;
            var jumped = Recent(lastDodge, WhiffDodgeBefore) || Recent(lastJump, WhiffJumpPressBefore);
            if (w.AtGoal && jumped) { if (w.DMin >= WhiffSaveClose) return false; }
            else if (w.DMin >= WhiffClose || !w.Approach || !(w.Facing || jumped)) return false;
            if (w.NearOpp <= WhiffOpponentNear || demos.Any(t => Math.Abs(t - w.TMin) < WhiffDemoWindow)) return false;
            foreach (var (from, to) in ballJumps)
            {
                if (to < w.TMin - WhiffJumpBefore || to > w.TMin + WhiffJumpAfter) continue;
                if (w.Dist.Any(x => x.T >= from - 0.04 && x.T <= to + 0.04 && x.D < WhiffJumpNear)) return false;
            }
            return true;
        }

        void EndApproach(string name, Whiff w)
        {
            if (!IsWhiff(w, name)) return;
            var a = AccOf(name);
            a.Whiffs++;
            if (w.Y < -Third) a.WhiffDef++;
            if (w.Y > Third) a.WhiffOff++;
        }

        Pri PriOf(int id) { if (!pri.TryGetValue(id, out var d)) pri[id] = d = new Pri(); return d; }
        Acc AccOf(string name) { if (!acc.TryGetValue(name, out var a)) acc[name] = a = new Acc(); return a; }
        int? TeamOf(Pri? d) => d?.TeamActor is int ta && teamOfTeamActor.TryGetValue(ta, out var t) ? t : null;
        Pri? PriOfCar(int car) => carPri.TryGetValue(car, out var p) ? pri.GetValueOrDefault(p) : null;
        double BoostOfCar(int car) => carPri.TryGetValue(car, out var p) ? boost.GetValueOrDefault(p) : 0;

        var fi = -1;
        foreach (var f in replay.GetProperty("network_frames").GetProperty("frames").EnumerateArray())
        {
            fi++;
            var now = f.GetProperty("time").GetDouble();
            if (fi == 0) firstTime = now;
            frameTimes.Add(now);

            foreach (var a in f.GetProperty("new_actors").EnumerateArray())
            {
                var id = a.GetProperty("actor_id").GetInt32();
                var n = kind[id] = objs[a.GetProperty("object_id").GetInt32()];
                if (ownerOfCar.ContainsKey(id)) ownerOfCar[id] = -1; // a reused id: the old car's player does not own this one
                if (myDemo is var (at, wreck) && wreck == id) myDemo = (at, -1); // my next car can get the same id
                if (n == "Archetypes.Teams.Team0") teamOfTeamActor[id] = 0;
                if (n == "Archetypes.Teams.Team1") teamOfTeamActor[id] = 1;
                if (n == Ball)
                {
                    ball = (ReadVec(a.GetProperty("initial_trajectory").GetProperty("location")) ?? new Vec(0, 0, 93), default);
                    prevBall = null;
                }
            }
            foreach (var d in f.GetProperty("deleted_actors").EnumerateArray())
            {
                var id = d.GetInt32();
                carState.Remove(id); carPri.Remove(id); compCar.Remove(id); carNose.Remove(id);
                demolished.Remove(id); boostRead.Remove(id);
            }
            foreach (var u in f.GetProperty("updated_actors").EnumerateArray())
            {
                var id = u.GetProperty("actor_id").GetInt32();
                var attr = u.GetProperty("attribute");
                switch (objs[u.GetProperty("object_id").GetInt32()])
                {
                    case "TAGame.RBActor_TA:ReplicatedRBState":
                        var rb = attr.GetProperty("RigidBody");
                        var st = (ReadVec(rb.GetProperty("location")), ReadVec(rb.GetProperty("linear_velocity")) ?? default);
                        var k = kind.GetValueOrDefault(id);
                        if (k == Ball)
                        {
                            ball = st;
                            if (st.Item1 is Vec bp)
                            {
                                if (prevBall is { } pb && BallJump(pb.Pos, pb.Vel, bp, st.Item2, now - pb.T) is var (jump, bounce)
                                    && jump > (bounce ? WhiffBallJumpBounce : WhiffBallJump))
                                    ballJumps.Add((pb.T, now));
                                prevBall = (now, bp, st.Item2);
                            }
                        }
                        else if (k == Car)
                        {
                            carState[id] = st;
                            carNose[id] = Nose(rb.GetProperty("rotation"));
                        }
                        break;
                    case "TAGame.CarComponent_TA:ReplicatedActive":
                        // odd values mean the component (jump, double jump, flip) just became active
                        if (attr.TryGetProperty("Byte", out var active) && active.GetInt32() % 2 == 1
                            && compCar.TryGetValue(id, out var jc) && PriOfCar(jc)?.Name is string jn)
                        {
                            var ck = kind.GetValueOrDefault(id) ?? "";
                            if (ck.Contains("Dodge")) lastDodge[jn] = now;
                            else if (ck.Contains("Jump")) lastJump[jn] = now;
                        }
                        break;
                    case "ProjectX.GRI_X:MatchGuid" or "ProjectX.GRI_X:MatchGUID":
                        if (attr.TryGetProperty("String", out var guid) && guid.ValueKind == JsonValueKind.String && guid.GetString() is { Length: > 0 } named) matchGuid ??= named;
                        break;
                    case "TAGame.GameEvent_Soccar_TA:bOverTime": // sent when it changes, so a match without overtime never has it
                        overtime |= attr.TryGetProperty("Boolean", out var extra) && extra.ValueKind == JsonValueKind.True;
                        break;
                    case "Engine.Pawn:PlayerReplicationInfo":
                        carPri[id] = Actor(attr);
                        // a demolition is reported after the car lost its player (-1): keep the last real one
                        if (carPri[id] >= 0 || !ownerOfCar.ContainsKey(id)) ownerOfCar[id] = carPri[id];
                        break;
                    case "TAGame.CarComponent_TA:Vehicle": compCar[id] = Actor(attr); break;
                    case "TAGame.CarComponent_Boost_TA:ReplicatedBoost":
                        boostCompVal[id] = attr.GetProperty("ReplicatedBoost").GetProperty("boost_amount").GetInt32() * 100 / 255.0;
                        boostRead.Add(id);
                        break;
                    case "Engine.PlayerReplicationInfo:PlayerName": PriOf(id).Name = attr.GetProperty("String").GetString(); break;
                    case "Engine.PlayerReplicationInfo:Team": PriOf(id).TeamActor = Actor(attr); break;
                    case "TAGame.PRI_TA:BallTouches":
                        var d = PriOf(id);
                        var touches = attr.GetProperty("Int").GetInt32();
                        if (touches > d.Touches && !string.IsNullOrEmpty(d.Name))
                        {
                            lastTouch[d.Name] = lastTouchAny = now;
                            if (TeamOf(d) is int tt) shotPending.Add((now + ShotEval, d.Name, tt == 0 ? 1 : -1));
                        }
                        d.Touches = touches;
                        break;
                    case var o when o.StartsWith("TAGame.Car_TA:ReplicatedDemolish"):
                        if (!demosSeen.Add(attr.GetRawText())) break;
                        if (Victim(attr) is int victim && ownerOfCar.TryGetValue(victim, out var owner))
                        {
                            demos.Add(now);
                            if (pri.GetValueOrDefault(owner)?.Name == myName) myDemo = (now, carPri.ContainsKey(victim) ? victim : -1);
                        }
                        else if (demolished.Add(id)) demos.Add(now);
                        break;
                }
            }

            foreach (var (comp, val) in boostCompVal)
                if (compCar.TryGetValue(comp, out var car) && carPri.TryGetValue(car, out var p)) boost[p] = val;

            // live play starts when the ball leaves the kickoff spot and ends on a goal; the script also counted from the goal to the kickoff
            if (!live && (!awaitKickoff || likeTheScript) && ball?.Pos is Vec b0 && (Math.Abs(b0.X) > 5 || Math.Abs(b0.Y) > 5))
            {
                live = true;
                liveStart = now;
            }
            if (goalFrames.TryGetValue(fi, out var scoringTeam))
            {
                live = inPlay = false;
                awaitKickoff = true;
                foreach (var n in stoodAt.Keys.ToList()) Moved(n);
                // an approach still open when the goal goes in (a missed save) is judged now
                foreach (var (wn, w) in whiffState) EndApproach(wn, w);
                whiffState.Clear(); shotPending.Clear();
                if (scoringTeam is 0 or 1) teamScore[scoringTeam.Value]++;
                var snap = new OrderedDictionary<string, (int? Team, Vec Pos, double Boost)>();
                foreach (var (car, (pos, _)) in carState)
                {
                    var d = PriOfCar(car);
                    if (!string.IsNullOrEmpty(d?.Name) && pos is Vec at) snap[d.Name] = (TeamOf(d), at, BoostOfCar(car));
                }
                var startFrame = fi;
                while (startFrame > kickoffFrame && now - frameTimes[startFrame - 1] <= WatchBefore) startFrame--;
                (kickoffFrame, wasOnSpot) = (fi + 1, false);
                scoredAgainst.Add((now, scoringTeam, snap,
                    BoostKnown: boostRead.Any(c => compCar.TryGetValue(c, out var of) && PriOfCar(of)?.Name == myName),
                    // no car of mine but the demolished one, in case the replay still lists it
                    Demolished: myDemo is var (hit, wreck) && now - hit <= RespawnTime && carState.Keys.All(c => c == wreck || PriOfCar(c)?.Name != myName),
                    startFrame));
                continue;
            }
            var dt = f.GetProperty("delta").GetDouble();
            var onSpot = ball?.Pos is Vec bs && Math.Abs(bs.X) <= 5 && Math.Abs(bs.Y) <= 5;
            if (onSpot && !wasOnSpot) kickoffFrame = fi;
            wasOnSpot = onSpot;
            if (onSpot) awaitKickoff = inPlay = false; // also before overtime, which no goal announces
            else if (!awaitKickoff && ball is not null) inPlay = true;
            if (inPlay && dt is > 0 and <= 0.5)
            {
                played += dt;
                var here = new HashSet<string>();
                foreach (var (car, (pos, _)) in carState)
                {
                    if (PriOfCar(car)?.Name is not { Length: > 0 } n || pos is not Vec at) continue;
                    here.Add(n);
                    if (stoodAt.TryGetValue(n, out var s) && (at - s.Pos).Length <= IdleRadius) continue;
                    Moved(n);
                    stoodAt[n] = (at, played);
                }
                foreach (var gone in stoodAt.Keys.Where(k => !here.Contains(k)).ToList()) Moved(gone); // demolished or left
            }
            if (!live || dt <= 0 || dt > 0.5) continue;

            players.Clear();
            foreach (var (car, (pos, vel)) in carState)
            {
                var d = PriOfCar(car);
                if (d?.Name is null || TeamOf(d) is not int tm || pos is not Vec at) continue;
                var sgn = tm == 0 ? 1 : -1;      // team 0 defends -y; make "forward" positive for everyone
                players.Add(new(d.Name, tm, at.MirrorY(sgn), vel, BoostOfCar(car), sgn, carNose.GetValueOrDefault(car)));
            }
            var bpos = ball?.Pos ?? new Vec(0, 0, 93);
            var bvel = ball?.Vel ?? default;

            // shot attempts: read the ball's path shortly after each touch
            for (var i = 0; i < shotPending.Count; i++)
            {
                var (evalTime, name, sgn) = shotPending[i];
                if (now < evalTime) continue;
                shotPending.RemoveAt(i--);
                double fy = bvel.Y * sgn, yMe = bpos.Y * sgn;
                if (yMe > 0 && fy > ShotMinVy)
                {
                    var t = (5120 - yMe) / fy;
                    if (t < ShotMaxT && Math.Abs(bpos.X + bvel.X * t) < ShotHalfW) AccOf(name).ShotAttempts++;
                }
            }

            ballJumps.RemoveAll(j => j.To < now - 2);
            foreach (var (nm, tm, pos, vel, bst, sgn, nose) in players)
            {
                var a = AccOf(nm);
                a.Team = tm;
                a.T += dt;
                var spd = vel.Length;
                a.Speed += spd * dt;
                if (spd >= Supersonic) a.Supersonic += dt;
                a.Boost += bst * dt;
                if (bst < 1) a.ZeroBoost += dt;
                if (bst > 99) a.FullBoost += dt;
                if (pos.Y < -Third) a.DefThird += dt;
                if (pos.Y > Third) a.OffThird += dt;
                var bm = bpos.MirrorY(sgn);      // ball in this player's mirrored frame
                if (pos.Y > bm.Y) a.AheadOfBall += dt;
                if (pos.Z > 250) a.Air += dt;
                if (pos.Z < 25) a.Ground += dt;
                var distBall = (pos - bm).Length;
                a.DistBall += distBall * dt;

                // Every teammate counts (one in 2v2, two in 3v3, none in 1v1). With one teammate each rule reduces to the
                // 2v2 original exactly: behind all = behind the one, nearest = the one, any close = the one close.
                var mates = players.Where(q => q.Team == tm && q.Name != nm).ToList();
                if (mates.Count > 0)
                {
                    if (mates.All(m => pos.Y < m.Pos.Y)) a.LastMan += dt;
                    var nearest = mates.Min(m => (pos - m.Pos).Length);
                    var allAhead = pos.Y > bm.Y && mates.All(m => m.Pos.Y > bm.Y);
                    a.MateDist += nearest * dt;
                    if (allAhead) a.BothAhead += dt;
                    if (mates.Count >= teammates)
                    {
                        a.TeamT += dt;
                        a.TeamDist += nearest * dt;
                        if (allAhead) a.TeamAhead += dt;
                    }

                    double ClosingOn(Vec carPos, Vec carVel)
                    {
                        var r = bm - carPos;
                        var dist = r.Length;
                        return carVel.MirrorY(sgn).Dot(r) / (dist == 0 ? 1.0 : dist);
                    }
                    var closeMates = distBall < DcDistance ? mates.Where(m => (m.Pos - bm).Length < DcDistance).ToList() : [];
                    if (closeMates.Count > 0)
                    {
                        if (now - a.DcLastNear > DcGap)
                        {
                            a.DcStart = now;
                            a.DcStartY = bm.Y;
                            a.DcStartDiff = teamScore[tm] - teamScore[1 - tm];
                            a.DcStartKickoff = now - liveStart < 3;
                            a.DcCommitted = a.DcTouched = a.DcCounted = a.DcStrictCounted = false;
                        }
                        a.DcLastNear = now;
                        var meIn = ClosingOn(pos, vel);
                        var theirs = closeMates.Max(m => ClosingOn(m.Pos, m.Vel));
                        a.DcCommitted |= meIn > DcClosing && theirs > DcClosing;
                        var strict = meIn > DcStrictClosing && theirs > DcStrictClosing;
                        a.DcTouched |= ballJumps.Any(j => j.To >= a.DcStart - DcTouchBefore);
                        if (a.DcCommitted && a.DcTouched && !a.DcCounted)
                        {
                            a.DcCounted = true;
                            a.DoubleCommits++;
                            if (a.DcStartY < -Third) a.DcDef++; else if (a.DcStartY > Third) a.DcOff++; else a.DcMid++;
                            if (a.DcStartDiff > 0) a.DcAhead++; else if (a.DcStartDiff < 0) a.DcBehind++; else a.DcTied++;
                            if (a.DcStartKickoff) a.DcKickoff++;
                        }
                        // at most one strict commit per double commit
                        if (a.DcCounted && strict && !a.DcStrictCounted)
                        {
                            a.DcStrictCounted = true;
                            a.DcStrict++;
                            if (a.DcStartY < -Third) a.DcsDef++;
                            if (a.DcStartDiff < 0) a.DcsBehind++;
                        }
                    }
                }

                // whiffs, in raw world coordinates
                var rel = bpos - pos.MirrorY(sgn);
                var dball = rel.Length;
                if (dball == 0) dball = 1.0;
                var rv = vel - bvel;
                var closing = rv.Dot(rel) / dball;
                double NearestOpponent()
                {
                    var raw = pos.MirrorY(sgn);
                    return players.Where(q => q.Team != tm).Select(q => (q.Pos.MirrorY(q.Sgn) - raw).Length).DefaultIfEmpty(double.MaxValue).Min();
                }
                if (!whiffState.TryGetValue(nm, out var ws))
                {
                    if (dball < WhiffStart && closing > WhiffClosing && rv.Length > DribbleRel
                        && now - lastTouch.GetValueOrDefault(nm, -1e9) > 1.0 && now >= whiffCool.GetValueOrDefault(nm)
                        && now - liveStart > 3)
                    {
                        var approach = closing / Math.Max(rv.Length, 1);
                        var facing = nose.Length == 0 ? 0 : nose.Dot(rel) / (nose.Length * dball);
                        whiffState[nm] = ws = new Whiff
                        {
                            T0 = now, DMin = dball, TMin = now, Y = pos.Y, NearOpp = NearestOpponent(),
                            Approach = approach >= WhiffApproachCos, Facing = facing >= WhiffFacingCos,
                            AtGoal = bvel.MirrorY(sgn).Y < -WhiffSaveBallSpeed,
                        };
                        ws.Dist.Add((now, dball));
                    }
                }
                else
                {
                    ws.Dist.Add((now, dball));
                    if (dball < ws.DMin) { ws.DMin = dball; ws.TMin = now; ws.Y = pos.Y; ws.NearOpp = NearestOpponent(); }
                    if (lastTouchAny >= ws.T0 - 0.05)
                    {
                        whiffState.Remove(nm); whiffCool[nm] = now + 0.5;
                    }
                    else if (now - ws.TMin > WhiffSettle)
                    {
                        whiffState.Remove(nm); whiffCool[nm] = now + 1.5;
                        EndApproach(nm, ws);
                    }
                }

                if (prevBoost.TryGetValue(nm, out var prev))
                {
                    if (bst > prev + 0.5) a.BoostCollected += bst - prev;
                    else if (bst < prev) a.BoostUsed += prev - bst;
                }
                prevBoost[nm] = bst;
            }
        }

        foreach (var n in stoodAt.Keys.ToList()) Moved(n);

        var myTeam = acc.TryGetValue(myName, out var mine) ? mine.Team : Int(header[myName], "Team");
        var conceded = new List<ConcededGoal>();
        var moments = new List<ConcededMoment>();
        foreach (var (time, scoringTeam, snap, boostKnown, justDemolished, startFrame) in scoredAgainst)
        {
            if (scoringTeam == myTeam) continue;
            // a goal without a team could be ours, so it is no moment; Conceded counts it, as the script does
            void Moment(ConcededGoal? where)
            {
                if (scoringTeam is not null) moments.Add(new(RoundInt(time - firstTime), justDemolished ? null : where, boostKnown, justDemolished, startFrame));
            }
            if (!snap.TryGetValue(myName, out var me0)) { Moment(null); continue; }
            var sgn = me0.Team == 0 ? 1 : -1;
            var mates = snap.Where(s => s.Value.Team == me0.Team && s.Key != myName).Select(s => s.Value.Pos.Y * sgn).ToList();
            // last back = behind every teammate; MateY is the deepest teammate (the only one in 2v2)
            var y = me0.Pos.Y * sgn;
            conceded.Add(new(
                TimeSeconds: RoundInt(time - firstTime),
                MyY: RoundInt(y),
                DistOwnGoal: RoundInt(new Vec(me0.Pos.X, y + 5120, 0).Length),
                MyBoost: RoundInt(me0.Boost),
                LastBack: mates.Count > 0 && mates.All(m => y < m),
                MateY: mates.Count > 0 ? RoundInt(mates.Min()) : null));
            Moment(conceded[^1]);
        }

        var stats = new Dictionary<string, IReadOnlyDictionary<string, double>>();
        foreach (var (nm, a) in acc)
        {
            var t = a.T == 0 ? 1 : a.T;
            double Pct(double x) => Round(100 * x / t, 1);
            var h = header.GetValueOrDefault(nm);
            var shots = Int(h, "Shots");
            var attempts = Math.Max(a.ShotAttempts, shots);
            var row = new Dictionary<string, double>
            {
                ["team"] = a.Team, ["minutes"] = Round(t / 60, 2),
                ["avg_speed"] = Round(a.Speed / t), ["pct_supersonic"] = Pct(a.Supersonic),
                ["avg_boost"] = Round(a.Boost / t, 1), ["pct_zero_boost"] = Pct(a.ZeroBoost), ["pct_full_boost"] = Pct(a.FullBoost),
                ["boost_per_min"] = Round(a.BoostCollected / (t / 60)), ["used_per_min"] = Round(a.BoostUsed / (t / 60)),
                ["pct_def_third"] = Pct(a.DefThird), ["pct_off_third"] = Pct(a.OffThird),
                ["pct_ahead_of_ball"] = Pct(a.AheadOfBall), ["pct_air"] = Pct(a.Air), ["pct_ground"] = Pct(a.Ground),
                ["avg_dist_ball"] = Round(a.DistBall / t), ["pct_last_man"] = Pct(a.LastMan),
                ["avg_mate_dist"] = Round(a.MateDist / t), ["pct_both_ahead"] = Pct(a.BothAhead),
                ["double_commits"] = a.DoubleCommits,
                ["dc_strict"] = a.DcStrict, ["dcs_def"] = a.DcsDef, ["dcs_behind"] = a.DcsBehind,
                ["dc_def"] = a.DcDef, ["dc_mid"] = a.DcMid, ["dc_off"] = a.DcOff,
                ["dc_ahead"] = a.DcAhead, ["dc_tied"] = a.DcTied, ["dc_behind"] = a.DcBehind, ["dc_kickoff"] = a.DcKickoff,
                ["touches"] = pri.Values.FirstOrDefault(d => d.Name == nm)?.Touches ?? 0,
                ["whiffs"] = a.Whiffs, ["whiff_def"] = a.WhiffDef, ["whiff_off"] = a.WhiffOff,
                ["shot_attempts"] = attempts, ["missed_shots"] = attempts - shots,
                ["score"] = Int(h, "Score"), ["goals"] = Int(h, "Goals"), ["assists"] = Int(h, "Assists"),
                ["saves"] = Int(h, "Saves"), ["shots"] = shots,
            };
            if (a.Idle > 0) row["idle_seconds"] = Round(a.Idle); // only when it happened: not one of the script's numbers
            if (a.TeamT >= TeamMin) // nor are these: absent in 1v1 and in games saved before they existed
            {
                row[Baseline.TeamDistance] = Round(a.TeamDist / a.TeamT / CarLength, 1);
                row[Baseline.TeamAhead] = Round(100 * a.TeamAhead / a.TeamT, 1);
            }
            stats[nm] = row;
        }

        int myScore = Int(props, $"Team{myTeam}Score"), opScore = Int(props, $"Team{1 - myTeam}Score");
        return new RocketLeagueMetrics
        {
            File = file,
            Date = ReplayDate.Local(Str(props, "Date"), ReplayDate.Epoch(props), TimeZoneInfo.Local),
            Map = Str(props, "MapName"),
            TeamSize = props.TryGetProperty("TeamSize", out var ts) ? ts.GetInt32() : null,
            Me = myName,
            PlayerId = me,
            MyTeam = myTeam,
            Result = myScore > opScore ? "W" : "L",
            Score = $"{myScore}-{opScore}",
            LengthSeconds = RoundInt(props.TryGetProperty("TotalSecondsPlayed", out var len) ? len.GetDouble() : 0),
            Players = stats,
            Conceded = conceded,
            ConcededMoments = moments,
            MatchGuid = matchGuid,
            Overtime = overtime,
            Counting = likeTheScript ? 0 : RocketLeagueMetrics.CurrentCounting,
        };
    }

    static Vec? ReadVec(JsonElement e) => e.ValueKind == JsonValueKind.Object
        ? new Vec(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("z").GetDouble())
        : null;

    /// <summary>The car's nose direction from its rotation quaternion; zero when the replay has none.</summary>
    static Vec Nose(JsonElement q)
    {
        if (q.ValueKind != JsonValueKind.Object) return default;
        double x = q.GetProperty("x").GetDouble(), y = q.GetProperty("y").GetDouble(), z = q.GetProperty("z").GetDouble(), w = q.GetProperty("w").GetDouble();
        return new Vec(1 - 2 * (y * y + z * z), 2 * (x * y + w * z), 2 * (x * z - w * y));
    }

    /// <summary>
    /// How much the ball's velocity changed between two updates beyond gravity. Near the floor, ceiling or a wall the
    /// component normal to that surface is left out, since a bounce flips it; Bounce says that happened.
    /// </summary>
    static (double Jump, bool Bounce) BallJump(Vec p0, Vec v0, Vec p1, Vec v1, double dt)
    {
        var d = v1 - v0 - new Vec(0, 0, -650 * dt);
        bool Any(Func<Vec, bool> near) => near(p0) || near(p1);
        bool nx = Any(p => Math.Abs(p.X) > 3800), ny = Any(p => Math.Abs(p.Y) > 4800), nz = Any(p => p.Z < 160 || p.Z > 1850);
        return (new Vec(nx ? 0 : d.X, ny ? 0 : d.Y, nz ? 0 : d.Z).Length, nx || ny || nz);
    }

    /// <summary>The demolished car's actor id: a plain number, or an active-actor object in newer replays. Null when the replay does not say.</summary>
    static int? Victim(JsonElement attr)
    {
        if (attr.ValueKind != JsonValueKind.Object) return null;
        foreach (var shape in attr.EnumerateObject()) // Demolish, DemolishFx or DemolishExtended
            if (shape.Value.ValueKind == JsonValueKind.Object && shape.Value.TryGetProperty("victim", out var v))
                return v.ValueKind switch
                {
                    JsonValueKind.Number => v.GetInt32(),
                    JsonValueKind.Object when v.TryGetProperty("actor", out var a) => a.GetInt32(),
                    _ => null,
                };
        return null;
    }

    static int Actor(JsonElement attr) => attr.GetProperty("ActiveActor").GetProperty("actor").GetInt32();

    static int Int(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) ? v.GetInt32() : 0;

    static string Str(JsonElement obj, string name) => obj.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    static int RoundInt(double x) => (int)Round(x);

    /// <summary>
    /// Python's round(): the nearest value with that many decimals to the exact binary number, exact ties to even.
    /// Math.Round(x, digits) multiplies first and so gets e.g. 1.05 wrong (1.0 instead of 1.1).
    /// </summary>
    internal static double Round(double x, int digits = 0)
    {
        // An exact tie needs a fraction that is a multiple of 1/2^(digits+1); then scaling by 10^digits is exact too.
        if (digits == 0 || Math.ScaleB(x, digits + 1) % 1 == 0)
        {
            var p = Math.Pow(10, digits);
            return Math.Round(x * p, MidpointRounding.ToEven) / p;
        }
        return double.Parse(x.ToString("F" + digits, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }
}
