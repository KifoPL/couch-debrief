using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>
/// The still the header coach holds while the window is in the background (inactive, hidden or minimised): awake, chin propped
/// on one hand, looking at the player, with a small teal pause mark. Drawn once on focus loss: no timer, no clip, no transition
/// (issue #61; pose and mark from the approved art, variant B).
/// </summary>
public static class JohnRest
{
    /// <summary>softSmile, teeth collapsed, dimple 0.</summary>
    static readonly double[] SoftSmile = [-34, -2, -22, 5, -10, 8, 0, 8, 10, 8, 22, 5, 34, -2, 26, 10, 12, 15, 0, 15, -12, 15, -26, 10, -34, -2,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    static readonly Dictionary<CoachId, JohnFrame> Frames = [];

    /// <summary>The coach's resting frame: the pose with its springs at rest, blink 0, not tracking. Built once per coach.</summary>
    public static JohnFrame Frame(CoachId coach) => Frames.TryGetValue(coach, out var hit) ? hit : Frames[coach] = Build(coach);

    static JohnFrame Build(CoachId coach)
    {
        var v = JohnClips.Of(coach).Defaults.ToDictionary(kv => kv.Key, kv => (double[])kv.Value.Clone());
        v["body.rot"] = [-2]; v["body.y"] = [3]; v["body.sq"] = [-.025]; v["seat.dip"] = [2];
        v["face"] = [0, 0];
        if (coach == CoachId.John) // the others keep the face they rest with
        {
            v["look"] = [0, 6];
            v["lids"] = [-22, -22, -4, 42, 42, -10, -22, -22, -4, 42, 42, -10];
            v["brows"] = [0, -6, 3, 0, -6, -3];
            v["mouth"] = (double[])SoftSmile.Clone(); v["mouth.s"] = [1.15, 1.15];
        }
        v["cable"] = [8, 18];
        v["handL"] = [178, 350, -24, 1];
        return Still(new(v));
    }

    /// <summary>A pose that nothing moves: springs at rest, no effects in the air.</summary>
    internal static JohnFrame Still(Pose pose, Clip? clip = null, Scene scene = Scene.Couch)
    {
        var sim = new JohnSim();
        sim.Reset(JohnRig.Targets(pose, 0, default, scene));
        return new(pose, sim.Snapshot(), false, clip);
    }

    /// <summary>The pause mark like a z: stage x, y, scale, opacity, degrees.</summary>
    static readonly double[] Mark = [330, 116, 1.4, 1, 8];
    static readonly IPen MarkLine = new Pen(new ImmutableSolidColorBrush(Color.Parse("#2E9CA3")), 8, null, PenLineCap.Round, PenLineJoin.Round);
    static readonly Geometry Bars = Geometry.Parse("M-8,-12 L-8,12 M8,-12 L8,12");

    /// <summary>The pause mark, in stage coordinates, drawn after the rig like the z's: couch teal, never tinted.</summary>
    public static void DrawPause(DrawingContext ctx)
    {
        var m = Mark;
        using (ctx.PushOpacity(m[3]))
        using (ctx.PushTransform(Matrix.CreateScale(m[2], m[2]) * Matrix.CreateRotation(m[4] * Math.PI / 180) * Matrix.CreateTranslation(m[0], m[1])))
            ctx.DrawGeometry(null, MarkLine, Bars);
    }
}
