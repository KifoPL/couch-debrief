using System.Text.Json;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>The easings of the rig (the issue #12 prototype's john-anim.html, top of the script).</summary>
public static class Ease
{
    static Func<double, double> Back(double s) => t => 1 + (s + 1) * Math.Pow(t - 1, 3) + s * Math.Pow(t - 1, 2);

    public static readonly IReadOnlyDictionary<string, Func<double, double>> ByName = new Dictionary<string, Func<double, double>>
    {
        ["lin"] = t => t,
        ["in"] = t => t * t,
        ["out"] = t => 1 - (1 - t) * (1 - t),
        ["io"] = t => t < .5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2,
        ["in3"] = t => t * t * t,
        ["out3"] = t => 1 - Math.Pow(1 - t, 3),
        ["io3"] = t => t < .5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2,
        ["sine"] = t => .5 - .5 * Math.Cos(Math.PI * t),
        ["back"] = Back(1.70158),
        ["backBig"] = Back(3.2),
        ["inBack"] = t => (1.70158 + 1) * t * t * t - 1.70158 * t * t,
        ["hold"] = t => t < 1 ? 0 : 1,
    };
}

/// <summary>One keyframe: the ease shapes the segment that ends at this key.</summary>
public readonly record struct Key(double T, double[] V, Func<double, double> Ease);

/// <summary>Every channel's value at one moment. Scalars are one-element arrays.</summary>
public sealed class Pose(Dictionary<string, double[]> values)
{
    readonly Dictionary<string, double[]> _v = values;
    public double[] this[string channel] => _v[channel];
    public double S(string channel) => _v[channel][0];
    public IEnumerable<string> Channels => _v.Keys;

    /// <summary>Component lerp of every channel, for the short blend where a clip jumps (a loop wraps or the state changes).</summary>
    public static Pose Lerp(Pose a, Pose b, double u) => new(b._v.ToDictionary(kv => kv.Key, kv =>
    {
        var x = a._v[kv.Key];
        return kv.Value.Select((y, i) => x[i] + (y - x[i]) * u).ToArray();
    }));
}

/// <summary>In, loop and out segments of a reaction, in clip ms: play in, repeat the loop while the state lasts, play out.</summary>
public sealed record Segments(double InEnd, double LoopStart, double LoopEnd, double OutStart);

/// <summary>One effect: what, when it starts and how long it lasts (ms), from where to where (stage units), how big. <see cref="X"/> null: from the raised fingertip.</summary>
public readonly record struct Fx(string Kind, double Start, double Lasts, double? X, double Y, double Dx, double Dy, double Scale);

public sealed class Clip
{
    public required string Name { get; init; }
    public required double Duration { get; init; }
    /// <summary>The clip drives a fake cursor and the eyes follow it (idle-cursor-follow).</summary>
    public bool Cursor { get; init; }
    /// <summary>Hands riding props: handL → "pad", handR → "pen" in the notes clip.</summary>
    public IReadOnlyDictionary<string, string>? Attach { get; init; }
    public Segments? Segments { get; init; }
    /// <summary>The moment (ms) that shows the clip best when nothing moves.</summary>
    public double Hold { get; init; }
    /// <summary>Little things in the air around the coach (hearts, notes, sparks), by the clip's own time.</summary>
    public Fx[] Fx { get; init; } = [];
    /// <summary>The coach's rest value of every channel.</summary>
    public required IReadOnlyDictionary<string, double[]> Defaults { get; init; }
    public required IReadOnlyDictionary<string, (Key[]? Base, Key[][] Adds)> Tracks { get; init; }

    /// <summary>The pure pose at clip time t (ms, wrapped): per channel the base track (or the rest value) plus every layer.</summary>
    public Pose Eval(double t)
    {
        t = ((t % Duration) + Duration) % Duration;
        var v = new Dictionary<string, double[]>(Defaults.Count);
        foreach (var (name, rest) in Defaults)
        {
            var x = Tracks.TryGetValue(name, out var c) && c.Base is { } b ? Sample(b, t) : (double[])rest.Clone();
            if (c.Adds is { } adds)
                foreach (var add in adds)
                {
                    var y = Sample(add, t);
                    for (var i = 0; i < x.Length; i++) x[i] += y[i];
                }
            v[name] = x;
        }
        return new Pose(v);
    }

    public static double[] Sample(Key[] keys, double t)
    {
        if (t <= keys[0].T) return (double[])keys[0].V.Clone();
        if (t >= keys[^1].T) return (double[])keys[^1].V.Clone();
        var i = 1;
        while (keys[i].T < t) i++;
        var (a, b) = (keys[i - 1], keys[i]);
        var u = b.Ease((t - a.T) / (b.T - a.T));
        var o = new double[a.V.Length];
        for (var j = 0; j < o.Length; j++) o[j] = a.V[j] + (b.V[j] - a.V[j]) * u;
        return o;
    }
}

/// <summary>
/// One coach's clips, read from the coach's file the first time that coach is on screen: the approved clips with every helper expanded
/// to plain keys. John's file is <c>clips.json</c>; the others hold their own idle, win, laugh and loss, and John's watching, notes and sleep with
/// their own resting face. The files are exported from the approved animation page and are the port's source of truth; do not hand-edit them.
/// </summary>
public sealed class JohnClips
{
    static readonly Lazy<JohnClips>[] Coaches = [.. Enum.GetValues<CoachId>().Select(c => new Lazy<JohnClips>(() => new(c)))];
    public static JohnClips Of(CoachId coach) => Coaches[(int)coach].Value;

    /// <summary>What John's clips are called in his file.</summary>
    static readonly Dictionary<string, string> Johns = new() { ["idle"] = "idle-sit", ["win"] = "proud", ["laugh"] = "roast-gentle" };

    public static readonly IReadOnlyDictionary<string, (double Hz, double Zeta)> Springs =
        Load(CoachId.John).GetProperty("springs").EnumerateObject().ToDictionary(p => p.Name, p => (p.Value.GetProperty("hz").GetDouble(), p.Value.GetProperty("zeta").GetDouble()));

    readonly bool _john;
    readonly Lazy<CoachLook> _look;
    public CoachLook Look => _look.Value;
    public IReadOnlyDictionary<string, double[]> Defaults { get; }
    public IReadOnlyDictionary<string, Clip> All { get; }

    JohnClips(CoachId coach)
    {
        _john = coach == CoachId.John;
        var root = Load(coach);
        _look = new(() => new(coach, root.GetProperty("look")));
        Defaults = root.GetProperty("defaults").EnumerateObject().ToDictionary(p => p.Name, p => Values(p.Value));
        All = root.GetProperty("clips").EnumerateObject().ToDictionary(p => p.Name, p => Read(p.Name, p.Value));
    }

    /// <summary>The coach's file: clips, rest values and look.</summary>
    internal static JsonElement Load(CoachId coach)
    {
        using var stream = typeof(JohnClips).Assembly.GetManifestResourceStream($"{coach.ToString().ToLowerInvariant()}-clips.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }

    public Clip Get(string name) => All[_john ? Johns.GetValueOrDefault(name, name) : name];

    Clip Read(string name, JsonElement c)
    {
        Segments? seg = null;
        if (c.GetProperty("segments") is { ValueKind: JsonValueKind.Object } s)
            seg = new(Values(s.GetProperty("in"))[1], Values(s.GetProperty("loop"))[0], Values(s.GetProperty("loop"))[1], Values(s.GetProperty("out"))[0]);
        var duration = c.GetProperty("duration").GetDouble();
        if (seg is null && name is "win" or "laugh" or "loss") seg = new(duration, 0, duration, duration); // drawn to loop as a whole
        return new Clip
        {
            Name = name,
            Duration = duration,
            Hold = c.TryGetProperty("hold", out var hold) ? hold.GetDouble() : seg?.LoopStart ?? 0,
            Cursor = c.GetProperty("cursor").GetBoolean(),
            Attach = c.GetProperty("attach") is { ValueKind: JsonValueKind.Object } a ? a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!) : null,
            Segments = seg,
            Fx = c.TryGetProperty("fx", out var fx) ? [.. fx.EnumerateArray().Select(ReadFx)] : [],
            Defaults = Defaults,
            Tracks = c.GetProperty("channels").EnumerateObject().ToDictionary(p => p.Name, p => (
                p.Value.GetProperty("base") is { ValueKind: JsonValueKind.Array } b ? Keys(b) : null,
                p.Value.GetProperty("add").EnumerateArray().Select(Keys).ToArray())),
        };
    }

    static Fx ReadFx(JsonElement f)
    {
        double N(int i) => f[i].GetDouble();
        return new(f[0].GetString()!, N(1), N(2), f[3].ValueKind == JsonValueKind.String ? null : N(3), N(4), N(5), N(6), f.GetArrayLength() > 7 ? N(7) : 1);
    }

    static Key[] Keys(JsonElement track) => [.. track.EnumerateArray().Select(k =>
    {
        var e = k.GetArrayLength() > 2 ? k[2].GetString()! : "io";
        return new Key(k[0].GetDouble(), Values(k[1]), Ease.ByName[e]);
    }).OrderBy(k => k.T)];

    internal static double[] Values(JsonElement v) => v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetDouble())] : [v.GetDouble()];
}
