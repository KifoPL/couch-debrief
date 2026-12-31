using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>
/// How one coach is drawn on the shared rig: colours, resting gaze, and the drawings the rig puts on the body (hair, details, cap faces, hat,
/// tool, effects). Read from the coach's own file, exported with the clips from the approved animation page.
/// </summary>
public sealed record CoachLook
{
    public static CoachLook Of(CoachId coach) => JohnClips.Of(coach).Look;

    public CoachId Coach { get; }
    public IBrush Shell { get; init; }
    public IBrush Shade { get; init; }
    public IBrush Lid { get; init; }
    public IBrush MouthShadow { get; init; }
    public IBrush Ink { get; }
    public IBrush Well { get; }
    public IPen LidLine { get; }
    public IPen MouthLine { get; }
    public IPen? Outline { get; }
    /// <summary>The colour of drawn lips, or null for a mouth of ink.</summary>
    public IBrush? Lips { get; }
    /// <summary>Lashes this many times the drawn length; 0 for none.</summary>
    public double Lash { get; }
    /// <summary>Tall anime eyes with a flick at the outer corner.</summary>
    public bool Anime { get; }
    /// <summary>Where the caps rest, and how far down they are when the upper lid does not move.</summary>
    public Point Rest { get; }
    public double LidRest { get; }
    /// <summary>How far a full-size cap may leave the middle of its well.</summary>
    public double CapMax { get; }
    /// <summary>Points of the cable: x, y and how much each follows the tip.</summary>
    public double[][] Cable { get; }
    /// <summary>0: the hair hides it.</summary>
    public double CableWidth { get; }
    public Geometry Body { get; }
    public Geometry Brow { get; }
    public Drawing Back { get; }
    public Drawing TailL { get; }
    public Drawing TailR { get; }
    public Drawing Tip { get; }
    public Drawing Details { get; }
    public Drawing Cap { get; }
    public Drawing Front { get; }
    public Drawing Hat { get; }
    public Drawing Tool { get; }
    public Drawing Torch { get; }
    public Drawing Nails { get; }
    public Drawing Thumb { get; }
    public Drawing Finger { get; }
    public IReadOnlyDictionary<string, Drawing> Fx { get; }

    internal CoachLook(CoachId coach, JsonElement look)
    {
        double N(string name) => look.TryGetProperty(name, out var v) ? v.GetDouble() : 0;
        IBrush B(string name) => new ImmutableSolidColorBrush(Color.Parse(look.GetProperty(name).GetString()!));
        Drawing D(string name) => new(look.TryGetProperty(name, out var parts) ? parts : null);
        Coach = coach;
        (Shell, Shade, Lid, MouthShadow, Ink, Well) = (B("shell"), B("shade"), B("lid"), B("mouthShadow"), B("ink"), B("well"));
        LidLine = new Pen(B("line"), N("lineW"), null, PenLineCap.Round);
        MouthLine = new Pen(B("mouthLine"), 8, null, PenLineCap.Flat, PenLineJoin.Round);
        Outline = look.TryGetProperty("outline", out _) ? new Pen(B("outline"), 14, null, PenLineCap.Flat, PenLineJoin.Round) : null;
        Lips = look.TryGetProperty("lips", out _) ? B("lips") : null;
        Lash = N("lash");
        Anime = look.TryGetProperty("anime", out _);
        var rest = JohnClips.Values(look.GetProperty("rest"));
        (Rest, LidRest, CapMax, CableWidth) = (new(rest[0], rest[1]), N("lidRest"), N("capMax"), N("cableW"));
        Cable = [.. look.GetProperty("cable").EnumerateArray().Select(JohnClips.Values)];
        (Body, Brow) = (Geometry.Parse(look.GetProperty("body").GetString()!), Geometry.Parse(look.GetProperty("brow").GetString()!));
        (Back, TailL, TailR, Tip, Details, Cap, Front) = (D("back"), D("tailL"), D("tailR"), D("tip"), D("details"), D("cap"), D("front"));
        (Hat, Tool, Torch, Nails, Thumb, Finger) = (D("hat"), D("tool"), D("torch"), D("nails"), D("thumb"), D("finger"));
        Fx = look.GetProperty("fx").EnumerateObject().ToDictionary(p => p.Name, p => new Drawing(p.Value));
    }

    /// <summary>A few shapes drawn together.</summary>
    public sealed class Drawing
    {
        /// <summary>One shape; with Blushes its opacity follows the blush channel.</summary>
        sealed record Part(Geometry Shape, IBrush? Fill, IPen? Line, Matrix At, bool Blushes);

        readonly Part[] _parts;
        internal Drawing(JsonElement? parts) => _parts = parts is { } p ? [.. p.EnumerateArray().Select(Read)] : [];

        public void Draw(DrawingContext ctx, double blush = 1)
        {
            foreach (var p in _parts)
                using (ctx.PushOpacity(p.Blushes ? Math.Clamp(blush, 0, 1) : 1))
                using (ctx.PushTransform(p.At))
                    ctx.DrawGeometry(p.Fill, p.Line, p.Shape);
        }

        static Part Read(JsonElement p)
        {
            bool Has(string name) => p.TryGetProperty(name, out _);
            IBrush? B(string name) => p.TryGetProperty(name, out var v)
                ? new ImmutableSolidColorBrush(Color.Parse(v.GetString()!), p.TryGetProperty("o", out var o) ? o.GetDouble() : 1) : null;
            var line = B("stroke");
            var m = p.TryGetProperty("m", out var at) ? JohnClips.Values(at) : [1, 0, 0, 1, 0, 0];
            return new(Geometry.Parse(p.GetProperty("d").GetString()!), B("fill"),
                line is null ? null : new Pen(line, p.GetProperty("w").GetDouble(), null, Has("cap") ? PenLineCap.Round : PenLineCap.Flat, Has("join") ? PenLineJoin.Round : PenLineJoin.Miter),
                new Matrix(m[0], m[1], m[2], m[3], m[4], m[5]), Has("blush"));
        }
    }
}
