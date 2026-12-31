using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>
/// Which clip a coach plays and where in it. Idle loops; after <see cref="DozeAfter"/> with nobody around he
/// dozes off (<c>idle-doze-to-sleep</c> up to 4.7 s) and holds <c>idle-sleep</c>; a wake plays the start-awake end of
/// <c>idle-cursor-follow</c>. A reaction (watching, notes, win, laugh, loss) plays its in segment from idle, repeats its loop
/// while it is the target, then plays its out back to idle; a new reaction cuts straight into its own in. Where a clip jumps (a loop wraps, a state change cuts in) the
/// pose blends over <see cref="BlendMs"/>, so no part ever pops. On a tile (<see cref="OnTile"/>) there are only two whole clips: idle, and win for the picked coach.
/// </summary>
public sealed class JohnDirector
{
    public enum Act { Sit, Doze, Sleep, Wake, In, Loop, Out, Tile }

    public static readonly TimeSpan DozeAfter = TimeSpan.FromMinutes(3);
    public const double BlendMs = 220, TileBlendMs = 260;
    const double SleepFrom = 4700, WakeFrom = 7340;

    readonly JohnClips _clips;
    Clip Sit => _clips.Get("idle");
    Clip Waking => _clips.Get("idle-cursor-follow");

    public Act Now { get; private set; }
    public Clip Clip { get; private set; }
    /// <summary>Clip time, ms.</summary>
    public double T { get; private set; }
    /// <summary>The reaction clip the state asks for, or null for idle.</summary>
    public string? Target { get; set; }
    /// <summary>The caps may follow the cursor: only while he sits awake (or has just woken).</summary>
    public bool FollowsCursor => Now is Act.Sit or Act.Wake || (Now is Act.Tile && Target is null);
    public bool Asleep => Now is Act.Doze or Act.Sleep;

    double _idle;
    Pose? _from;
    double _blend, _blendMs = BlendMs;

    /// <summary>Starts on the target's in segment, or idle: asleep (the days-off mood) or sitting.</summary>
    public JohnDirector(CoachId coach, string? target, bool asleep)
    {
        _clips = JohnClips.Of(coach);
        Target = target;
        (Now, Clip) = target is { } t ? (Act.In, _clips.Get(t)) : asleep ? (Act.Sleep, _clips.Get("idle-sleep")) : (Act.Sit, Sit);
    }

    JohnDirector(CoachId coach, string? target, double at)
    {
        _clips = JohnClips.Of(coach);
        (Now, Target, Clip) = (Act.Tile, target, _clips.Get(target ?? "idle"));
        T = target is null ? at : 0;
    }

    /// <summary>The coach on a tile: idle from <paramref name="at"/> (so six tiles never move as one), or the target clip, over and over.</summary>
    public static JohnDirector OnTile(CoachId coach, string? target, double at) => new(coach, target, at);

    /// <summary>The static held pose of a state, for when motion is off: the reaction's best moment, or idle at rest.</summary>
    public static Pose Held(CoachId coach, string? target, bool asleep)
    {
        var clip = JohnClips.Of(coach).Get(target ?? (asleep ? "idle-sleep" : "idle"));
        return clip.Eval(target is null ? 0 : clip.Hold);
    }

    /// <summary>Someone moved the cursor over the window: he stays awake.</summary>
    public void Poke() => _idle = 0;

    /// <summary>The cursor went over him while he dozes or sleeps: he starts awake.</summary>
    public void Wake()
    {
        if (Asleep) Go(Act.Wake, Waking, WakeFrom);
    }

    public Pose Current()
    {
        var p = Clip.Eval(T);
        if (_from is null || _blend <= 0) return p;
        var u = 1 - _blend / _blendMs;
        return Pose.Lerp(_from, p, Now == Act.Tile ? u * u * (3 - 2 * u) : 1 - (1 - u) * (1 - u));
    }

    public void Advance(double ms)
    {
        if (_blend > 0) _blend -= ms;
        switch (Now)
        {
            // reaction to reaction: straight into the new in (the blend covers the jump), so notes start as the replay lands
            case Act.In or Act.Loop or Act.Out when Target is { } next && (_clips.Get(next) != Clip || Now == Act.Out): Go(Act.In, _clips.Get(next), 0); break;
            case Act.In or Act.Loop when Target is null: Go(Act.Out, Clip, Clip.Segments!.OutStart); break;
            case Act.Sit when Target is { } t: Go(Act.In, _clips.Get(t), 0); break;
            case Act.Doze or Act.Sleep when Target is not null: Go(Act.Wake, Waking, WakeFrom); break;
            case Act.Tile when _clips.Get(Target ?? "idle") is var clip && clip != Clip: Go(Act.Tile, clip, 0); break;
        }
        T += ms;
        _idle += ms;
        switch (Now)
        {
            case Act.Sit:
                T %= Clip.Duration;
                if (_idle >= DozeAfter.TotalMilliseconds) Go(Act.Doze, _clips.Get("idle-doze-to-sleep"), 0);
                break;
            case Act.Doze when T >= SleepFrom: Go(Act.Sleep, _clips.Get("idle-sleep"), T - SleepFrom); break;
            case Act.Sleep or Act.Tile: T %= Clip.Duration; break;
            case Act.Wake when T >= Clip.Duration: ToSit(); break;
            case Act.In when T >= Clip.Segments!.InEnd: Now = Act.Loop; break;
            case Act.Loop when T >= Clip.Segments!.LoopEnd: Go(Act.Loop, Clip, Clip.Segments.LoopStart + T - Clip.Segments.LoopEnd); break;
            case Act.Out when T >= Clip.Duration: ToSit(); break;
        }
    }

    void ToSit()
    {
        Go(Act.Sit, Sit, 0);
        _idle = 0;
    }

    void Go(Act act, Clip clip, double t)
    {
        _from = Current();
        _blend = _blendMs = act == Act.Tile ? TileBlendMs : BlendMs;
        (Now, Clip, T) = (act, clip, t);
    }
}
