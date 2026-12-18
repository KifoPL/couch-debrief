using System.Text.Json;

namespace CouchDebrief.App.John;

/// <summary>The easings of the rig (docs/design-mockups/animate-john-prototype/anim/john-anim.html, top of the script).</summary>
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

public sealed class Clip
{
    public required string Name { get; init; }
    public required double Duration { get; init; }
    public string? Tone { get; init; }
    /// <summary>The clip drives a fake cursor and the eyes follow it (idle-cursor-follow).</summary>
    public bool Cursor { get; init; }
    /// <summary>Hands riding props: handL → "pad", handR → "pen" in the notes clip.</summary>
    public IReadOnlyDictionary<string, string>? Attach { get; init; }
    public Segments? Segments { get; init; }
    public required IReadOnlyDictionary<string, (Key[]? Base, Key[][] Adds)> Tracks { get; init; }

    /// <summary>The pure pose at clip time t (ms, wrapped): per channel the base track (or the rest value) plus every layer.</summary>
    public Pose Eval(double t)
    {
        t = ((t % Duration) + Duration) % Duration;
        var v = new Dictionary<string, double[]>(JohnClips.Defaults.Count);
        foreach (var (name, rest) in JohnClips.Defaults)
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
/// John's animation clips, read from clips.json: the approved clips of anim/john-anim.html with every helper expanded to
/// plain keys (exported with <c>JOHN.exportClips()</c>). This file is the port's source of truth; do not hand-edit it.
/// </summary>
public static class JohnClips
{
    public static readonly IReadOnlyDictionary<string, double[]> Defaults;
    public static readonly IReadOnlyDictionary<string, (double Hz, double Zeta)> Springs;
    public static readonly IReadOnlyDictionary<string, Clip> All;

    static JohnClips()
    {
        using var stream = typeof(JohnClips).Assembly.GetManifestResourceStream("john-clips.json")!;
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        Defaults = root.GetProperty("defaults").EnumerateObject().ToDictionary(p => p.Name, p => Values(p.Value));
        Springs = root.GetProperty("springs").EnumerateObject()
            .ToDictionary(p => p.Name, p => (p.Value.GetProperty("hz").GetDouble(), p.Value.GetProperty("zeta").GetDouble()));
        All = root.GetProperty("clips").EnumerateObject().ToDictionary(p => p.Name, p => Read(p.Name, p.Value));
    }

    public static Clip Get(string name) => All[name];

    static Clip Read(string name, JsonElement c)
    {
        static string? Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        Segments? seg = null;
        if (c.GetProperty("segments") is { ValueKind: JsonValueKind.Object } s)
            seg = new(Values(s.GetProperty("in"))[1], Values(s.GetProperty("loop"))[0], Values(s.GetProperty("loop"))[1], Values(s.GetProperty("out"))[0]);
        return new Clip
        {
            Name = name,
            Duration = c.GetProperty("duration").GetDouble(),
            Tone = Str(c.GetProperty("tone")),
            Cursor = c.GetProperty("cursor").GetBoolean(),
            Attach = c.GetProperty("attach") is { ValueKind: JsonValueKind.Object } a ? a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!) : null,
            Segments = seg,
            Tracks = c.GetProperty("channels").EnumerateObject().ToDictionary(p => p.Name, p => (
                p.Value.GetProperty("base") is { ValueKind: JsonValueKind.Array } b ? Keys(b) : null,
                p.Value.GetProperty("add").EnumerateArray().Select(Keys).ToArray())),
        };
    }

    static Key[] Keys(JsonElement track) => [.. track.EnumerateArray().Select(k =>
    {
        var e = k.GetArrayLength() > 2 ? k[2].GetString()! : "io";
        return new Key(k[0].GetDouble(), Values(k[1]), Ease.ByName[e]);
    }).OrderBy(k => k.T)];

    static double[] Values(JsonElement v) => v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetDouble())] : [v.GetDouble()];
}
