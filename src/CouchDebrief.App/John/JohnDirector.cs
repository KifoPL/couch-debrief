namespace CouchDebrief.App.John;

/// <summary>
/// Which clip John plays and where in it. Idle: <c>idle-sit</c> loops; after <see cref="DozeAfter"/> with nobody around he
/// dozes off (<c>idle-doze-to-sleep</c> up to 4.7 s) and holds <c>idle-sleep</c>; a wake plays the start-awake end of
/// <c>idle-cursor-follow</c>. A reaction (watching, notes, roast-*, proud) plays its in segment from idle, repeats its loop
/// while it is the target, then plays its out back to idle; a new reaction cuts straight into its own in. Where a clip jumps (a loop wraps, a state change cuts in) the
/// pose blends over <see cref="BlendMs"/>, so no part ever pops.
/// </summary>
public sealed class JohnDirector
{
    public enum Act { Sit, Doze, Sleep, Wake, In, Loop, Out }

    public static readonly TimeSpan DozeAfter = TimeSpan.FromMinutes(3);
    public const double BlendMs = 220;
    const double SleepFrom = 4700, WakeFrom = 7340;

    static Clip Sit => JohnClips.Get("idle-sit");
    static Clip Doze => JohnClips.Get("idle-doze-to-sleep");
    static Clip Sleep => JohnClips.Get("idle-sleep");
    static Clip Waking => JohnClips.Get("idle-cursor-follow");

    public Act Now { get; private set; }
    public Clip Clip { get; private set; }
    /// <summary>Clip time, ms.</summary>
    public double T { get; private set; }
    /// <summary>The reaction clip the state asks for, or null for idle.</summary>
    public string? Target { get; set; }
    /// <summary>The caps may follow the cursor: only while he sits awake (or has just woken).</summary>
    public bool FollowsCursor => Now is Act.Sit or Act.Wake;
    public bool Asleep => Now is Act.Doze or Act.Sleep;

    double _idle;
    Pose? _from;
    double _blend;

    /// <summary>Starts on the target's in segment, or idle: asleep (the days-off mood) or sitting.</summary>
    public JohnDirector(string? target, bool asleep)
    {
        Target = target;
        (Now, Clip) = target is { } t ? (Act.In, JohnClips.Get(t)) : asleep ? (Act.Sleep, Sleep) : (Act.Sit, Sit);
    }

    /// <summary>The static held pose of a state, for when motion is off: the reaction's loop start, or idle at rest.</summary>
    public static Pose Held(string? target, bool asleep) =>
        target is { } t ? JohnClips.Get(t).Eval(JohnClips.Get(t).Segments!.LoopStart) : (asleep ? Sleep : Sit).Eval(0);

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
        var u = 1 - _blend / BlendMs;
        return Pose.Lerp(_from, p, 1 - (1 - u) * (1 - u));
    }

    public void Advance(double ms)
    {
        if (_blend > 0) _blend -= ms;
        switch (Now)
        {
            // reaction to reaction: straight into the new in (the blend covers the jump), so notes start as the replay lands
            case Act.In or Act.Loop or Act.Out when Target is { } next && (next != Clip.Name || Now == Act.Out): Go(Act.In, JohnClips.Get(next), 0); break;
            case Act.In or Act.Loop when Target is null: Go(Act.Out, Clip, Clip.Segments!.OutStart); break;
            case Act.Sit when Target is { } t: Go(Act.In, JohnClips.Get(t), 0); break;
            case Act.Doze or Act.Sleep when Target is not null: Go(Act.Wake, Waking, WakeFrom); break;
        }
        T += ms;
        _idle += ms;
        switch (Now)
        {
            case Act.Sit:
                T %= Clip.Duration;
                if (_idle >= DozeAfter.TotalMilliseconds) Go(Act.Doze, Doze, 0);
                break;
            case Act.Doze when T >= SleepFrom: Go(Act.Sleep, Sleep, T - SleepFrom); break;
            case Act.Sleep: T %= Clip.Duration; break;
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
        _blend = BlendMs;
        (Now, Clip, T) = (act, clip, t);
    }
}
