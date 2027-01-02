using System.Text.Json;

namespace CouchDebrief.Tests;

/// <summary>
/// Builds just enough of rrrocket's JSON for the analyzer: player n drives car 10+n, owns PRI 20+n,
/// and has a jump component 30+n and a flip component 40+n.
/// </summary>
sealed class FakeReplay(int teamSize = 2)
{
    public const string Me = "1";
    static readonly string[] Objects =
    [
        "Archetypes.Teams.Team0", "Archetypes.Teams.Team1", "Archetypes.Ball.Ball_Default", "Archetypes.Car.Car_Default",
        "TAGame.Default__PRI_TA", "TAGame.RBActor_TA:ReplicatedRBState", "Engine.Pawn:PlayerReplicationInfo",
        "Engine.PlayerReplicationInfo:PlayerName", "Engine.PlayerReplicationInfo:Team", "TAGame.PRI_TA:BallTouches",
        "Engine.PlayerReplicationInfo:UniqueId",
        "Archetypes.CarComponents.CarComponent_Jump", "Archetypes.CarComponents.CarComponent_Dodge",
        "TAGame.CarComponent_TA:Vehicle", "TAGame.CarComponent_TA:ReplicatedActive",
        "Archetypes.CarComponents.CarComponent_Boost", "TAGame.CarComponent_Boost_TA:ReplicatedBoost", "TAGame.Car_TA:ReplicatedDemolish",
        "ProjectX.GRI_X:MatchGuid", "ProjectX.GRI_X:MatchGUID", "TAGame.GameEvent_Soccar_TA:bOverTime",
    ];
    const int BallId = 3;

    readonly List<object> _frames = [], _stats = [], _goals = [];
    List<object> _new = [NewActor(0, 0), NewActor(1, 1), NewActor(BallId, 2)], _updated = [];
    List<int> _deleted = [];

    static object NewActor(int id, int obj) =>
        new { actor_id = id, object_id = obj, initial_trajectory = new { location = new { x = 0, y = 0, z = 93 } } };

    FakeReplay Update(int id, string obj, object attribute)
    {
        _updated.Add(new { actor_id = id, object_id = Array.IndexOf(Objects, obj), attribute });
        return this;
    }

    // yaw in radians about z; the nose points along (cos yaw, sin yaw, 0)
    FakeReplay Body(int id, double x, double y, double z, double vx, double vy, double vz, double yaw = 0) =>
        Update(id, "TAGame.RBActor_TA:ReplicatedRBState", new
        {
            RigidBody = new
            {
                location = new { x, y, z }, linear_velocity = new { x = vx, y = vy, z = vz },
                rotation = new { x = 0.0, y = 0.0, z = Math.Sin(yaw / 2), w = Math.Cos(yaw / 2) },
            },
        });

    /// <summary>The first player added is the coached one. <paramref name="onlineId"/> "0" makes an Epic or console player.</summary>
    public FakeReplay Player(int n, string name, int team, string? onlineId = null)
    {
        _stats.Add(new { Name = name, OnlineID = onlineId ?? (_stats.Count == 0 ? Me : "other" + n), Team = team, Shots = 0 });
        _new.Add(NewActor(10 + n, 3));
        _new.Add(NewActor(20 + n, 4));
        _new.Add(NewActor(30 + n, Array.IndexOf(Objects, "Archetypes.CarComponents.CarComponent_Jump")));
        _new.Add(NewActor(40 + n, Array.IndexOf(Objects, "Archetypes.CarComponents.CarComponent_Dodge")));
        return Update(20 + n, "Engine.PlayerReplicationInfo:PlayerName", new { String = name })
            .Update(20 + n, "Engine.PlayerReplicationInfo:Team", new { ActiveActor = new { active = true, actor = team } })
            .Update(10 + n, "Engine.Pawn:PlayerReplicationInfo", new { ActiveActor = new { active = true, actor = 20 + n } })
            .Update(30 + n, "TAGame.CarComponent_TA:Vehicle", new { ActiveActor = new { active = true, actor = 10 + n } })
            .Update(40 + n, "TAGame.CarComponent_TA:Vehicle", new { ActiveActor = new { active = true, actor = 10 + n } });
    }

    public FakeReplay Ball(double x, double y, double z = 93, double vx = 0, double vy = 0, double vz = 0) => Body(BallId, x, y, z, vx, vy, vz);
    /// <summary>The match's id, under one of the two names the game's versions use.</summary>
    public FakeReplay Match(object guid, string name = "MatchGuid") => Update(1, "ProjectX.GRI_X:" + name, new { String = guid });
    /// <summary>The match says whether it is in overtime. Without a call the replay never does.</summary>
    public FakeReplay Overtime(bool on) => Update(1, "TAGame.GameEvent_Soccar_TA:bOverTime", new { Boolean = on });
    /// <summary>Player n's Epic account id, as the network data's UniqueId carries it.</summary>
    public FakeReplay Epic(int n, string epicId) =>
        Update(20 + n, "Engine.PlayerReplicationInfo:UniqueId", new { UniqueId = new { system_id = 11, remote_id = new { Epic = epicId }, local_id = 0 } });

    /// <summary>The nose points where the car moves (or +x when it stands still) unless <paramref name="yaw"/> says otherwise.</summary>
    public FakeReplay Car(int n, double x, double y, double z = 17, double vx = 0, double vy = 0, double vz = 0, double? yaw = null) =>
        Body(10 + n, x, y, z, vx, vy, vz, yaw ?? (vx == 0 && vy == 0 ? 0 : Math.Atan2(vy, vx)));
    /// <summary>Player n presses jump (an odd ReplicatedActive value means the component just became active).</summary>
    public FakeReplay Jump(int n) => Update(30 + n, "TAGame.CarComponent_TA:ReplicatedActive", new { Byte = 1 });
    public FakeReplay Touches(int n, int count) => Update(20 + n, "TAGame.PRI_TA:BallTouches", new { Int = count });

    /// <summary>Player n's boost, 0 to 255 as the game sends it. Without a call the replay has no reading.</summary>
    public FakeReplay Boost(int n, int amount)
    {
        _new.Add(NewActor(50 + n, Array.IndexOf(Objects, "Archetypes.CarComponents.CarComponent_Boost")));
        return Update(50 + n, "TAGame.CarComponent_TA:Vehicle", new { ActiveActor = new { active = true, actor = 10 + n } })
            .Update(50 + n, "TAGame.CarComponent_Boost_TA:ReplicatedBoost", new { ReplicatedBoost = new { boost_amount = amount } });
    }
    /// <summary>Player n's car is demolished by player <paramref name="by"/>'s; newer replays name the cars in an object (<paramref name="extended"/>).
    /// The attribute sits on the demolished car, or on player <paramref name="on"/>'s. As in real replays the car loses its player
    /// first; <paramref name="detach"/> false leaves that out.</summary>
    public FakeReplay Demolish(int n, int by, bool extended = false, int? on = null, bool detach = true)
    {
        if (detach) Detach(n);
        var attacker_velocity = new { x = 2200 + ++_hits, y = 0, z = 0 }; // no two hits are equally fast
        _demolish = (10 + (on ?? n), extended
            ? new { DemolishExtended = new { attacker = new { active = true, actor = 10 + by }, victim = new { active = true, actor = 10 + n }, attacker_velocity } }
            : new { Demolish = new { attacker = 10 + by, victim = 10 + n, attack_velocity = attacker_velocity } });
        return RepeatDemolish();
    }
    /// <summary>A keyframe sends the last demolition again, unchanged.</summary>
    public FakeReplay RepeatDemolish() => Update(_demolish.Holder, "TAGame.Car_TA:ReplicatedDemolish", _demolish.Attribute);
    int _hits;
    (int Holder, object Attribute) _demolish;
    /// <summary>Player n's car stays, but is nobody's any more: the game does this right before a demolition and when a player leaves.</summary>
    public FakeReplay Detach(int n) => Update(10 + n, "Engine.Pawn:PlayerReplicationInfo", new { ActiveActor = new { active = false, actor = -1 } });
    /// <summary>Player n's car and its boost leave the pitch.</summary>
    public FakeReplay Gone(int n) { _deleted.AddRange([10 + n, 50 + n]); return this; }
    /// <summary>Player n gets a new car, with the actor id of the old one.</summary>
    public FakeReplay Respawn(int n) => NewCar(n, n);
    /// <summary>A new car with the actor id of player n's old one, for player <paramref name="driver"/>; null: the replay does not say whose.</summary>
    public FakeReplay NewCar(int n, int? driver)
    {
        _new.Add(NewActor(10 + n, 3));
        return driver is { } d ? Update(10 + n, "Engine.Pawn:PlayerReplicationInfo", new { ActiveActor = new { active = true, actor = 20 + d } }) : this;
    }

    /// <summary>The frame that the next Frame() ends is the one where <paramref name="team"/> scores; null: the replay does not say who.</summary>
    public FakeReplay Goal(int? team)
    {
        _goals.Add(team is { } t ? new { frame = _frames.Count, PlayerTeam = t } : new { frame = _frames.Count });
        return this;
    }

    /// <summary>Ends the frame that the calls since the previous Frame() described.</summary>
    public FakeReplay Frame(double time, double delta = 0.1)
    {
        _frames.Add(new { time, delta, new_actors = _new, deleted_actors = _deleted, updated_actors = _updated });
        (_new, _updated, _deleted) = ([], [], []);
        return this;
    }

    /// <summary>The header's date, and its match start in seconds since 1970 (UTC; rrrocket writes 64-bit numbers as text).</summary>
    public FakeReplay Dated(string date, long? matchStartEpoch = null) { (_date, _epoch) = (date, matchStartEpoch?.ToString(System.Globalization.CultureInfo.InvariantCulture)); return this; }
    string? _date, _epoch;

    public JsonElement Build() => JsonSerializer.SerializeToElement(new
    {
        properties = new { TeamSize = teamSize, PlayerStats = _stats, Goals = _goals, Date = _date ?? "", MatchStartEpoch = _epoch ?? "0" },
        objects = Objects,
        network_frames = new { frames = _frames },
    });
}
