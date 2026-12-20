using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>Where the five simulated parts are: cable tip, face and mouth drag (body frame), and each eye's gaze (cap offset).</summary>
public sealed class JohnSim
{
    /// <summary>Fixed 120 Hz step, so a given time always gives the same frame.</summary>
    public const double Dt = 1000.0 / 120;
    public static readonly string[] Parts = ["tip", "face", "mouth", "eyeL", "eyeR"];
    readonly double[][] _p = new double[5][], _v = new double[5][];

    public IReadOnlyList<double[]> P => _p;

    public void Reset(double[][] targets)
    {
        for (var k = 0; k < 5; k++) { _p[k] = (double[])targets[k].Clone(); _v[k] = [0, 0]; }
    }

    /// <summary>a = w² (target − p) − 2 ζ w v, w = 2π hz; semi-implicit Euler as in the HTML player.</summary>
    public void Step(double[][] targets)
    {
        const double h = Dt / 1000;
        for (var k = 0; k < 5; k++)
        {
            var (hz, zeta) = JohnClips.Springs[Parts[k]];
            var w = 2 * Math.PI * hz;
            for (var i = 0; i < 2; i++)
            {
                _v[k][i] += (w * w * (targets[k][i] - _p[k][i]) - 2 * zeta * w * _v[k][i]) * h;
                _p[k][i] += _v[k][i] * h;
            }
        }
    }

    public double[][] Snapshot() => [.. _p.Select(p => (double[])p.Clone())];
}

/// <summary>Everything one drawn frame needs: the pose, the spring positions, and whether the caps follow the gaze springs.</summary>
public sealed record JohnFrame(Pose Pose, double[][] Springs, bool Tracking, IReadOnlyDictionary<string, string>? Attach, bool ShowCursor = false);

/// <summary>
/// Plays one clip the way <c>JOHN.frame(name, t)</c> does: the springs warm up over the 2.5 s before the first asked time and
/// then step forward, so rising times give the GIF frames.
/// </summary>
public sealed class ClipPlayback(Clip clip)
{
    readonly JohnSim _sim = new();
    double _t = double.NaN;

    double[][] Targets(double t)
    {
        var v = clip.Eval(t);
        return JohnRig.Targets(v, clip.Cursor ? v.S("lookW") : 0, clip.Cursor ? new Point(v["cursor"][0], v["cursor"][1]) : default);
    }

    public JohnFrame Frame(double t)
    {
        if (double.IsNaN(_t) || t < _t - 1e-6 || t - _t > 4000)
        {
            _t = Math.Floor((t - 2500) / JohnSim.Dt) * JohnSim.Dt;
            _sim.Reset(Targets(_t));
        }
        while (_t + JohnSim.Dt <= t + 1e-6) { _t += JohnSim.Dt; _sim.Step(Targets(_t)); }
        return new JohnFrame(clip.Eval(t), _sim.Snapshot(), clip.Cursor, clip.Attach, clip.Cursor);
    }

    /// <summary>One frame at t, from a fresh warm-up.</summary>
    public static JohnFrame At(string clip, double t) => new ClipPlayback(JohnClips.Get(clip)).Frame(t);
}

/// <summary>
/// John on the couch: the rig of anim/john-anim.html drawn with Avalonia's DrawingContext. Same parts, pivots and draw order
/// as the HTML's <c>apply()</c>; the stage is its viewBox (-42 40 596 447), John sits in his own 512 frame inside it.
/// </summary>
public static class JohnRig
{
    public static readonly Rect Stage = new(-42, 40, 596, 447);
    const double PlaceX = 226, PlaceY = 262, PlaceRot = -7, PlaceS = .66;
    static readonly Point EyeL = new(186, 206), EyeR = new(326, 206);

    // ---- body transform and the simulation's targets ----

    readonly record struct BodyXf(double C, double S, double Sx, double Sy, double Bx, double By)
    {
        public Point At(double x, double y)
        {
            double lx = (x - 256) * Sx, ly = (y - 424) * Sy;
            return new(256 + Bx + lx * C - ly * S, 424 + By + lx * S + ly * C);
        }
    }

    static BodyXf Body(Pose v)
    {
        var r = v.S("body.rot") * Math.PI / 180;
        double sq = v.S("body.sq"), p = v.S("body.puff");
        return new(Math.Cos(r), Math.Sin(r), (1 - .55 * sq) * p, (1 + sq) * p, v.S("body.x"), v.S("body.y"));
    }

    static Point ToStage(Point p)
    {
        var r = PlaceRot * Math.PI / 180;
        double c = Math.Cos(r), s = Math.Sin(r), x = (p.X - 256) * PlaceS, y = (p.Y - 262) * PlaceS;
        return new(PlaceX + x * c - y * s, PlaceY + x * s + y * c);
    }

    /// <summary>Where a cap goes for a cursor at a stage point: 23 (1 − e^(−d/70)) units toward it, in John's tilted frame.</summary>
    static double[] CursorLook(Point cursor, Point eye)
    {
        var e = ToStage(eye);
        double dx = cursor.X - e.X, dy = cursor.Y - e.Y, d = Math.Sqrt(dx * dx + dy * dy);
        if (d == 0) d = 1;
        var m = 23 * (1 - Math.Exp(-d / 70)) / d;
        var r = -PlaceRot * Math.PI / 180;
        double c = Math.Cos(r), s = Math.Sin(r);
        dx *= m; dy *= m;
        return [dx * c - dy * s, dx * s + dy * c];
    }

    /// <summary>The springs' targets: tip, face, mouth (body-moved points) and both gazes, lerped from the keyed look by <paramref name="lookW"/>.</summary>
    public static double[][] Targets(Pose v, double lookW, Point cursor)
    {
        var b = Body(v);
        var f = b.At(256, 230);
        var tip = b.At(352, 60);
        double[] Look(Point eye)
        {
            var k = v["look"];
            if (lookW <= 0) return [k[0], k[1]];
            var c = CursorLook(cursor, eye);
            return [k[0] + (c[0] - k[0]) * lookW, k[1] + (c[1] - k[1]) * lookW];
        }
        return [[tip.X, tip.Y], [f.X, f.Y], [f.X, f.Y], Look(EyeL), Look(EyeR)];
    }

    // ---- paint ----

    static IBrush B(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
    static IPen P(IBrush b, double w, PenLineCap cap = PenLineCap.Flat, PenLineJoin join = PenLineJoin.Miter) =>
        new Pen(b, w, null, cap, join);
    static readonly IBrush Cream = B("#FFF9F2"), Ink = B("#1D1B38"), Dish = B("#3B3866"), Gold = B("#FFC531"), GoldShade = B("#E59F12"),
        Teal = B("#2E9CA3"), TealDark = B("#1F7781"), TealFoot = B("#175A63"), Eraser = B("#D43D22"), Steel = B("#B4BACE");
    static readonly IPen InkLine = P(Ink, 7, PenLineCap.Round), DishLine = P(Dish, 7, PenLineCap.Round), ZLine = P(Teal, 8, PenLineCap.Round, PenLineJoin.Round),
        CursorLine = P(Cream, 3.5, join: PenLineJoin.Round), PenShade = P(GoldShade, 6, PenLineCap.Round), WoodLine = P(Cream, 2, join: PenLineJoin.Round),
        NibLine = P(Ink, 3, join: PenLineJoin.Round), MouthLine = P(Ink, 8, join: PenLineJoin.Round);

    /// <summary>Shell and shade per coach tone: the same two hexes <see cref="JohnTint"/> swaps. Honest is the drawn look.</summary>
    static readonly Dictionary<CoachTone, (IBrush Shell, IBrush Shade)> Tones = new()
    {
        [CoachTone.Gentle] = (B("#FF8468"), B("#E25C48")),
        [CoachTone.Honest] = (B("#FF5B3A"), B("#D43D22")),
        [CoachTone.Savage] = (B("#EE3D2A"), B("#BC2618")),
    };

    static Geometry G(string d) => Geometry.Parse(d);
    static readonly Geometry Brow = G("M-46,-13 C-46,-21 -40,-26 -32,-26 L32,-26 C40,-26 46,-21 46,-13 L46,20 L-46,20 Z"),
        Shell = G("M256,122 L350,122 C424,122 462,152 470,214 C477,270 494,330 482,382 C473,420 428,430 402,404 C380,382 372,350 322,350 L190,350 C140,350 132,382 110,404 C84,430 39,420 30,382 C18,330 35,270 42,214 C50,152 88,122 162,122 Z"),
        Dpad = G("M70,274 h14 v-14 h16 v14 h14 v16 h-14 v14 h-16 v-14 h-14 Z"),
        Dimple = G("M41,-33 C51,-32 58,-25 59,-14"),
        Rings = G("M-30,-74 L-30,-52 M-10,-74 L-10,-52 M10,-74 L10,-52 M30,-74 L30,-52"),
        PenBarrelShade = G("M5,-128 L5,-30"), PenWood = G("M-11,-27 L11,-27 L0,0 Z"), PenNib = G("M-4.5,-11 L4.5,-11 L0,0 Z"),
        Hand = G("M-30,2 C-30,-18 -16,-32 2,-32 C13,-32 22,-27 27,-18 C33,-25 44,-20 43,-10 C42,-2 35,3 31,7 C29,22 16,32 0,32 C-17,32 -30,19 -30,2 Z"),
        Crease = G("M24,-13 C20,-6 20,2 24,8"), Z = G("M-12,-12 L12,-12 L-12,12 L12,12"),
        Arrow = G("M0,0 L0,36 L9,28 L15,43 L22,40 L16,26 L28,26 Z");
    static readonly (double X, double Y, double Len)[] PadLines = [(-30, -28, 60), (-30, -6, 50), (-30, 16, 36)];
    static readonly double[][] Cable = [[256, 126, 0], [256, 96, .08], [262, 78, .22], [286, 70, .42], [314, 61, .68], [330, 74, .84], [352, 60, 1]];

    static Matrix Tr(double x, double y) => Matrix.CreateTranslation(x, y);
    static Matrix Rot(double deg) => Matrix.CreateRotation(deg * Math.PI / 180);
    static Matrix Sc(double x, double y) => Matrix.CreateScale(x, y);
    /// <summary>An SVG transform list ("A B C": C applies first) as one matrix.</summary>
    static Matrix Xf(params Matrix[] ops)
    {
        var m = ops[^1];
        for (var i = ops.Length - 2; i >= 0; i--) m *= ops[i];
        return m;
    }

    static (double X, double Y) ClampLen(double x, double y, double max)
    {
        var d = Math.Sqrt(x * x + y * y);
        return d > max ? (x * max / d, y * max / d) : (x, y);
    }

    static StreamGeometry Path(Action<StreamGeometryContext> draw)
    {
        var g = new StreamGeometry();
        using (var c = g.Open()) draw(c);
        return g;
    }

    /// <summary>The lid model of docs/john-expressions.md: an edge through the well circle (r 54) at heights yl, yr, sagging by sag.</summary>
    static (double Yl, double Yr, double Xl, double Xr, Point C1, Point C2) LidEdge(double yl, double yr, double sag)
    {
        const double R = 54;
        yl = Math.Clamp(yl, -R, R); yr = Math.Clamp(yr, -R, R);
        double xl = -Math.Sqrt(R * R - yl * yl), xr = Math.Sqrt(R * R - yr * yr);
        return (yl, yr, xl, xr, new(.4 * xr, yr + sag), new(.4 * xl, yl + sag));
    }

    /// <summary>The lid edge's height at x: the cubic from (xr, yr) to (xl, yl) runs right to left, so x(t) only falls.</summary>
    static double EdgeY((double Yl, double Yr, double Xl, double Xr, Point C1, Point C2) e, double x)
    {
        static double Bez(double a, double b, double c, double d, double t)
        {
            var u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }
        double lo = 0, hi = 1;
        for (var i = 0; i < 40; i++)
        {
            var mid = (lo + hi) / 2;
            if (Bez(e.Xr, e.C1.X, e.C2.X, e.Xl, mid) > x) lo = mid; else hi = mid;
        }
        return Bez(e.Yr, e.C1.Y, e.C2.Y, e.Yl, (lo + hi) / 2);
    }

    /// <summary>Each lash: distance out from the eye's centre, lean from upright (degrees), length.</summary>
    static readonly (double X, double Deg, double L)[] LashSpec = [(20, 8, 17), (34, 30, 20), (47, 52, 18)];

    /// <summary>
    /// Her three lashes on the outer half of one eye (side -1 left, +1 right), riding the upper lid edge: (base, control, tip)
    /// per lash, by the rule of the coach art README. Beyond the lid's end they sit on the top edge of the well.
    /// </summary>

    internal static (Point Base, Point Ctrl, Point Tip)[] Lashes(double yl, double yr, double sag, int side)
    {
        const double R = 54;
        var e = LidEdge(yl, yr, sag);
        return [.. LashSpec.Select(l =>
        {
            var bx = side * l.X;
            var (endX, endY) = side < 0 ? (e.Xl, e.Yl) : (e.Xr, e.Yr);
            // past the lid's end: the well's top edge, or the lid's own height where a low lid covers the well there
            var by = Math.Abs(bx) >= Math.Abs(endX) ? Math.Max(-Math.Sqrt(Math.Max(0, R * R - bx * bx)), endY) : EdgeY(e, bx);
            double a = l.Deg * Math.PI / 180, a3 = .3 * a;
            return (new Point(bx, by), new Point(bx + side * Math.Sin(a3) * .55 * l.L, by - Math.Cos(a3) * .55 * l.L),
                new Point(bx + side * Math.Sin(a) * l.L, by - Math.Cos(a) * l.L));
        })];
    }

    static StreamGeometry MouthPath(double[] a, int o) => Path(c =>
    {
        c.BeginFigure(new(a[o], a[o + 1]), true);
        for (var i = 0; i < 4; i++)
        {
            var k = o + 2 + i * 6;
            c.CubicBezierTo(new(a[k], a[k + 1]), new(a[k + 2], a[k + 3]), new(a[k + 4], a[k + 5]));
        }
        c.EndFigure(true);
    });

    /// <summary>Her lashes: ink, never tinted. Their freckles: shade circles (tinted) on both cheeks, static in the body frame.</summary>
    static readonly IPen LashLine = P(Ink, 6, PenLineCap.Round, PenLineJoin.Round);
    static readonly Point[] Freckles = [new(136, 282), new(154, 291), new(172, 282), new(340, 282), new(358, 291), new(376, 282)];

    /// <summary>Draws one frame in stage units (the caller maps the stage onto the control). She adds lashes, they freckles.</summary>
    public static void Draw(DrawingContext ctx, JohnFrame frame, CoachTone tone, CoachVariant variant = CoachVariant.He)
    {
        var v = frame.Pose;
        var st = frame.Springs;
        var (shell, shade) = Tones[tone];
        var shadeStroke9 = P(shade, 9, PenLineCap.Round, PenLineJoin.Round);
        var b = Body(v);
        var dip = v.S("seat.dip");

        // couch, pillow, seat shadow
        using (ctx.PushTransform(Tr(256, 478)))
        {
            ctx.DrawRectangle(TealFoot, null, new Rect(-196, -12, 30, 14), 4, 4);
            ctx.DrawRectangle(TealFoot, null, new Rect(166, -12, 30, 14), 4, 4);
            ctx.DrawRectangle(TealDark, null, new Rect(-200, -236, 400, 200), 44, 44);
            ctx.DrawRectangle(Teal, null, new Rect(-212, -100 + dip, 424, 90 - dip), 22, 22);
            ctx.DrawRectangle(Teal, null, new Rect(-240, -150, 76, 140), 34, 34);
            ctx.DrawRectangle(Teal, null, new Rect(164, -150, 76, 140), 34, 34);
        }
        var cushion = v["cushion"];
        using (ctx.PushTransform(Xf(Tr(378, 330 + cushion[0]), Rot(14 + cushion[1]))))
            ctx.DrawRectangle(Gold, null, new Rect(-46, -46, 92, 92), 22, 22);
        var air = Math.Clamp(-v.S("body.y") / 70, 0, 1);
        using (ctx.PushOpacity(1 - .45 * air))
            ctx.DrawEllipse(TealDark, null, new Point(226, 382 + dip), 128 * (1 + .5 * (b.Sx - 1)) * (1 - .35 * air), 10);

        using (ctx.PushTransform(Xf(Tr(PlaceX, PlaceY + dip), Rot(PlaceRot), Sc(PlaceS, PlaceS), Tr(-256, -262))))
        using (ctx.PushTransform(Xf(Tr(256 + b.Bx, 424 + b.By), Rot(v.S("body.rot")), Sc(b.Sx, b.Sy), Tr(-256, -424))))
        {
            // springs → body-local offsets
            (double X, double Y) Local(int k, double ax, double ay, double gain, double max)
            {
                var t = b.At(ax, ay);
                double dx = (st[k][0] - t.X) * gain, dy = (st[k][1] - t.Y) * gain;
                return ClampLen((dx * b.C + dy * b.S) / b.Sx, (-dx * b.S + dy * b.C) / b.Sy, max);
            }
            var tip = Local(0, 352, 60, 1, 46);
            var fd = Local(1, 256, 230, .55, 9);
            var md = Local(2, 256, 230, .6, 12);

            var cab = v["cable"];
            double cx = tip.X + cab[0], cy = tip.Y + cab[1];
            var pts = Cable.Select(q => new Point(q[0] + cx * q[2], q[1] + cy * q[2])).ToArray();
            ctx.DrawGeometry(null, shadeStroke9, Path(c =>
            {
                c.BeginFigure(pts[0], false);
                c.CubicBezierTo(pts[1], pts[2], pts[3]);
                c.CubicBezierTo(pts[4], pts[5], pts[6]);
                c.EndFigure(false);
            }));

            // gaze: spring-smoothed caps while tracking, keyed look otherwise
            var look = v["look"];
            double[] capL = frame.Tracking ? st[3] : look, capR = frame.Tracking ? st[4] : look;
            var cs = v.S("cap.s");
            var maxR = 23 + (1 - cs) * 27;
            var cl = ClampLen(capL[0], capL[1], maxR);
            var cr = ClampLen(capR[0], capR[1], maxR);
            double avgX = (cl.X + cr.X) / 2, avgY = (cl.Y + cr.Y) / 2;
            var face = v["face"];
            double fx = face[0] + fd.X + .2 * (avgX - 10), fy = face[1] + fd.Y + .14 * (avgY - 9);
            double mx = face[0] + md.X + .26 * (avgX - 10), my = face[1] + md.Y + .14 * (avgY - 9);

            var br = v["brows"];
            using (ctx.PushTransform(Xf(Tr(186 + br[0] + fx * .5, 117 + br[1] + fy * .5), Rot(br[2])))) ctx.DrawGeometry(shade, null, Brow);
            using (ctx.PushTransform(Xf(Tr(326 + br[3] + fx * .5, 117 + br[4] + fy * .5), Rot(br[5])))) ctx.DrawGeometry(shade, null, Brow);

            ctx.DrawGeometry(shell, null, Shell);
            ctx.DrawGeometry(shade, P(shade, 6, join: PenLineJoin.Round), Dpad);
            ctx.DrawEllipse(Gold, null, new Point(410, 298), 13, 13);
            ctx.DrawEllipse(Gold, null, new Point(438, 270), 13, 13);
            if (variant == CoachVariant.They)
                foreach (var f in Freckles) ctx.DrawEllipse(shade, null, f, 5.5, 5.5);

            var blink = v.S("blink");
            var lids = v["lids"];
            var es = v["eyes.s"];
            var rim = P(shade, 9);
            void Eye(double ecx, (double X, double Y) cap, int o, int side)
            {
                using var _ = ctx.PushTransform(Xf(Tr(ecx + fx, 206 + fy), Sc(es[0] * (1 + .05 * blink), es[1] * (1 - .09 * blink))));
                ctx.DrawEllipse(Cream, null, default, 54, 54);
                using (ctx.PushTransform(Xf(Tr(cap.X, cap.Y), Sc(cs, cs))))
                {
                    ctx.DrawEllipse(Ink, null, default, 27, 27);
                    ctx.DrawEllipse(Dish, null, default, 16, 16);
                    ctx.DrawEllipse(Cream, null, new Point(-9, -9), 5.5, 5.5);
                }
                var g = .35 * (cap.Y - 8); // the upper lid rides the gaze
                double Mix(double a) => a + (10 - a) * blink;
                double[] u = [Mix(lids[o] + g), Mix(lids[o + 1] + g), Mix(lids[o + 2])];
                double[] lo = [Mix(lids[o + 3]), Mix(lids[o + 4]), Mix(lids[o + 5])];
                lo[0] = Math.Max(lo[0], u[0]); lo[1] = Math.Max(lo[1], u[1]);
                var U = LidEdge(u[0], u[1], u[2]);
                var W = LidEdge(lo[0], lo[1], lo[2]);
                StreamGeometry Lid((double Yl, double Yr, double Xl, double Xr, Point C1, Point C2) e, double edge) => Path(c =>
                {
                    c.BeginFigure(new(-60, edge), true);
                    c.LineTo(new(60, edge));
                    c.LineTo(new(60, e.Yr));
                    c.LineTo(new(e.Xr, e.Yr));
                    c.CubicBezierTo(e.C1, e.C2, new(e.Xl, e.Yl));
                    c.LineTo(new(-60, e.Yl));
                    c.EndFigure(true);
                });
                ctx.DrawGeometry(shell, null, Lid(U, -60));
                ctx.DrawGeometry(shell, null, Lid(W, 60));
                ctx.DrawGeometry(null, InkLine, Path(c =>
                {
                    c.BeginFigure(new(U.Xr, U.Yr), false);
                    c.CubicBezierTo(U.C1, U.C2, new(U.Xl, U.Yl));
                    c.EndFigure(false);
                }));
                ctx.DrawEllipse(null, rim, default, 57, 57);
                if (variant != CoachVariant.She) return;
                ctx.DrawGeometry(null, LashLine, Path(c =>
                {
                    foreach (var (at, ctrl, tip) in Lashes(u[0], u[1], u[2], side))
                    {
                        c.BeginFigure(at, false);
                        c.QuadraticBezierTo(ctrl, tip);
                        c.EndFigure(false);
                    }
                }));
            }
            Eye(186, cl, 0, -1);
            Eye(326, cr, 6, 1);

            var m = v["mouth"];
            var mp = v["mouth.pos"];
            var ms = v["mouth.s"];
            using (ctx.PushTransform(Xf(Tr(256 + mx + mp[0], 300 + my + mp[1]), Rot(v.S("mouth.rot")), Sc(ms[0], ms[1]))))
            {
                var shape = MouthPath(m, 0);
                using (ctx.PushTransform(Tr(0, 9))) ctx.DrawGeometry(shade, P(shade, 8, join: PenLineJoin.Round), shape);
                ctx.DrawGeometry(null, P(new ImmutableSolidColorBrush(Color.Parse("#1D1B38"), Math.Clamp(m[52], 0, 1)), 7, PenLineCap.Round), Dimple);
                ctx.DrawGeometry(Ink, MouthLine, shape);
                ctx.DrawGeometry(Cream, null, MouthPath(m, 26));
            }

            var pad = v["pad"];
            var pen = v["pen"];
            var pl = v["pad.lines"];
            if (pad[3] > .02)
                using (ctx.PushTransform(Xf(Tr(pad[0], pad[1]), Rot(pad[2]), Sc(pad[3], pad[3]))))
                {
                    ctx.DrawRectangle(GoldShade, null, new Rect(-54, -68, 108, 136), 12, 12);
                    ctx.DrawRectangle(Cream, null, new Rect(-46, -56, 92, 116), 6, 6);
                    for (var i = 0; i < 3; i++)
                        if (pl[i] > .01) // the line written so far: the dash reveal of the HTML
                        {
                            var (x, y, len) = PadLines[i];
                            ctx.DrawLine(DishLine, new Point(x, y), new Point(x + len * Math.Min(pl[i], 1), y));
                        }
                    ctx.DrawGeometry(null, InkLine, Rings);
                    if (pen[3] > .02)
                        using (ctx.PushTransform(Xf(Tr(pen[0], pen[1]), Rot(pen[2]), Sc(pen[3], pen[3]))))
                        {
                            ctx.DrawRectangle(Eraser, null, new Rect(-11, -150, 22, 24), 8, 8);
                            ctx.DrawRectangle(Gold, null, new Rect(-11, -134, 22, 108));
                            ctx.DrawGeometry(null, PenShade, PenBarrelShade);
                            ctx.DrawRectangle(Steel, null, new Rect(-11, -136, 22, 10));
                            ctx.DrawGeometry(Cream, WoodLine, PenWood);
                            ctx.DrawGeometry(Ink, NibLine, PenNib);
                        }
                }

            // hands, optionally riding a prop
            static Point XfPt(double[] t, double px, double py)
            {
                var r = t[2] * Math.PI / 180;
                double c = Math.Cos(r), s = Math.Sin(r);
                return new(t[0] + (px * c - py * s) * t[3], t[1] + (px * s + py * c) * t[3]);
            }
            var handPen = P(shade, 5, join: PenLineJoin.Round);
            var creasePen = P(shade, 5, PenLineCap.Round);
            void HandAt(string ch, double flip)
            {
                var h = v[ch];
                if (h[3] <= .02) return;
                double x = h[0], y = h[1], r = h[2];
                var at = frame.Attach?.GetValueOrDefault(ch);
                if (at == "pad") { var q = XfPt(pad, -56 + h[0], 46 + h[1]); (x, y, r) = (q.X, q.Y, pad[2] + 12 + h[2]); }
                if (at == "pen")
                {
                    var inPad = XfPt(pen, h[0], -74 + h[1]);
                    var q = XfPt(pad, inPad.X, inPad.Y);
                    (x, y, r) = (q.X, q.Y, pad[2] + pen[2] - 62 + h[2]);
                }
                using var _ = ctx.PushTransform(Xf(Tr(x, y), Rot(r), Sc(flip * h[3], h[3])));
                using (ctx.PushTransform(Tr(0, 8))) ctx.DrawGeometry(shade, null, Hand);
                ctx.DrawGeometry(shell, handPen, Hand);
                ctx.DrawGeometry(null, creasePen, Crease);
            }
            HandAt("handL", 1);
            HandAt("handR", -1);
        }

        // z's and the clip's own cursor, in stage coords
        foreach (var name in (string[])["z1", "z2", "z3"])
        {
            var z = v[name];
            if (z[3] <= 0) continue;
            using (ctx.PushOpacity(z[3]))
            using (ctx.PushTransform(Xf(Tr(z[0], z[1]), Rot(z[4]), Sc(Math.Max(z[2], .01), Math.Max(z[2], .01)))))
                ctx.DrawGeometry(null, ZLine, Z);
        }
        var cur = v["cursor"];
        if (frame.ShowCursor && cur[2] > 0)
            using (ctx.PushOpacity(cur[2]))
            using (ctx.PushTransform(Tr(cur[0], cur[1])))
                ctx.DrawGeometry(Ink, CursorLine, Arrow);
    }
}
