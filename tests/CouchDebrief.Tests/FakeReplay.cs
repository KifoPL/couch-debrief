using System.Text.Json;

namespace CouchDebrief.Tests;

/// <summary>
/// Builds just enough of rrrocket's JSON for the analyzer: player n drives car 10+n, owns PRI 20+n,
/// and has a jump component 30+n and a flip component 40+n.
/// </summary>
sealed class FakeReplay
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
    ];
    const int BallId = 3;

    readonly List<object> _frames = [], _stats = [], _goals = [];
    List<object> _new = [NewActor(0, 0), NewActor(1, 1), NewActor(BallId, 2)], _updated = [];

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
    public FakeReplay Car(int n, double x, double y, double z = 17, double vx = 0, double vy = 0, double vz = 0) => Body(10 + n, x, y, z, vx, vy, vz);
    /// <summary>Player n's Epic account id, as the network data's UniqueId carries it.</summary>
    public FakeReplay Epic(int n, string epicId) =>
        Update(20 + n, "Engine.PlayerReplicationInfo:UniqueId", new { UniqueId = new { system_id = 11, remote_id = new { Epic = epicId }, local_id = 0 } });

    /// <summary>The nose points where the car moves (or +x when it stands still) unless <paramref name="yaw"/> says otherwise.</summary>
    public FakeReplay Car(int n, double x, double y, double z = 17, double vx = 0, double vy = 0, double vz = 0, double? yaw = null) =>
        Body(10 + n, x, y, z, vx, vy, vz, yaw ?? (vx == 0 && vy == 0 ? 0 : Math.Atan2(vy, vx)));
    /// <summary>Player n presses jump (an odd ReplicatedActive value means the component just became active).</summary>
    public FakeReplay Jump(int n) => Update(30 + n, "TAGame.CarComponent_TA:ReplicatedActive", new { Byte = 1 });
    public FakeReplay Touches(int n, int count) => Update(20 + n, "TAGame.PRI_TA:BallTouches", new { Int = count });

    /// <summary>The frame that the next Frame() ends is the one where <paramref name="team"/> scores.</summary>
    public FakeReplay Goal(int team)
    {
        _goals.Add(new { frame = _frames.Count, PlayerTeam = team });
        return this;
    }

    /// <summary>Ends the frame that the calls since the previous Frame() described.</summary>
    public FakeReplay Frame(double time, double delta = 0.1)
    {
        _frames.Add(new { time, delta, new_actors = _new, deleted_actors = Array.Empty<int>(), updated_actors = _updated });
        (_new, _updated) = ([], []);
        return this;
    }

    public JsonElement Build() => JsonSerializer.SerializeToElement(new
    {
        properties = new { TeamSize = 2, PlayerStats = _stats, Goals = _goals },
        objects = Objects,
        network_frames = new { frames = _frames },
    });
}
