using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

/// <summary>What is in the coach's bubble before his words: his eyes, the replay of a 1v1 with its player, the three dots. Shapes, keyframes, sizes and
/// times are the approved page's. It draws only when <see cref="Tick"/> finds something that moved.</summary>
public sealed class BubbleArt : Control
{
    static IBrush Paint(string color, double opacity = 1) => new ImmutableSolidColorBrush(Color.Parse(color), opacity);
    static readonly IBrush Paper = Paint("#FFF9F2"), Ink = Paint("#1D1B38"), Room = Paint("#15142A"), Blue = Paint("#5AA0FF"), Orange = Paint("#FF9F45"), Shell = Paint("#FF5B3A");

    /// <summary>The room the art of a stage takes in the bubble.</summary>
    public static Size SizeOf(TalkStage stage) => stage switch { TalkStage.Eyes => new(53, 26), TalkStage.Replay => new(140, 67), TalkStage.Dots => new(40, 26), _ => default };

    TalkStage _stage;
    Way _eyes, _lift, _replay, _dots;
    double _began;
    /// <summary>The pupils' way to the next place, and when the lids close; only while he watches a match.</summary>
    Way _look;
    double _blink = double.NegativeInfinity;
    int _glances;
    bool _still = true, _moved;

    /// <summary>How often it was drawn; a test counts.</summary>
    internal int Draws { get; private set; }

    public BubbleArt()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
        IsVisible = false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NamedPeer(this);

    /// <summary>To another stage: each part fades on its own, and the eyes rise beside the pitch; or all is there at once. Without <paramref name="moves"/> it is a still picture.</summary>
    public void Turn(TalkStage to, bool moves, bool fades)
    {
        fades &= moves;
        var now = FrameClock.Now;
        Way Fade(Way from, bool on, double wait, double ms) => fades ? new(from.At(now), on ? 1 : 0, now + wait, ms, Keyframes.Css) : Way.Stays(on ? 1 : 0);
        _eyes = Fade(_eyes, to is TalkStage.Eyes or TalkStage.Replay, 0, 200);
        _dots = Fade(_dots, to == TalkStage.Dots, 0, 250);
        _replay = to == TalkStage.Replay ? Fade(_replay, true, 250, 350) : Fade(_replay, false, 0, 250);
        var up = to == TalkStage.Replay ? 31 : 0;
        if (to != TalkStage.None) _lift = fades ? new(_lift.At(now), up, now, 600, Keyframes.Turn) : Way.Stays(up);
        if (to != _stage || !moves) (_began, _look, _blink, _glances) = (now, Way.Stays(0), double.NegativeInfinity, 0);
        (_stage, _still, _moved) = (to, !moves, true);
        IsVisible = fades || to != TalkStage.None;
        InvalidateVisual();
    }

    /// <summary>One look while he watches a match: to one side, to the other, back to the middle with a blink. Between two of them nothing moves.</summary>
    public void Glance()
    {
        var now = FrameClock.Now;
        var (to, ms) = (_glances++ % 3) switch { 0 => (-5, 400), 1 => (5, 240), _ => (0, 320) };
        if (to == 0) _blink = now + 80;
        _look = new(_look.At(now), to, now, ms, Keyframes.Css);
        _moved = true;
    }

    /// <summary>Draws the next frame if there is one. False when everything stands still.</summary>
    public bool Tick()
    {
        var now = FrameClock.Now;
        var moves = !_still && (_stage is TalkStage.Replay or TalkStage.Dots || !_eyes.Over(now) || !_lift.Over(now) || !_replay.Over(now) || !_dots.Over(now) || !_look.Over(now) || now < _blink + 160);
        if (moves || _moved) InvalidateVisual(); // and once more where it came to rest
        _moved = moves;
        if (!moves && _stage == TalkStage.None) IsVisible = false;
        return moves;
    }

    public override void Render(DrawingContext context)
    {
        Draws++;
        var now = FrameClock.Now;
        var bottom = Bounds.Height;
        var t = _still ? 0 : now - _began;
        if (_replay.At(now) is > 0 and var replay)
            using (context.PushOpacity(replay))
            {
                var p = t % 6000 / 60;
                using (context.PushTransform(Matrix.CreateTranslation(71, bottom - 67))) Pitch(context, p);
                using (context.PushTransform(Matrix.CreateTranslation(71, bottom - 13))) Player(context, p);
            }
        if (_eyes.At(now) is > 0 and var eyes)
            using (context.PushOpacity(eyes))
            using (context.PushTransform(Matrix.CreateTranslation(0, bottom - 24 - _lift.At(now))))
                Eyes(context, now, t);
        if (_dots.At(now) is > 0 and var dots)
            using (context.PushOpacity(dots))
                for (var i = 0; i < 3; i++)
                {
                    var hop = _stage == TalkStage.Dots && t > i * 140 ? Hop.At((t - i * 140) % 1100 / 11) : 0;
                    context.DrawEllipse(Paper, null, new Point(4.5 + 16 * i, bottom - 13 + hop), 4.5, 4.5);
                }
    }

    void Eyes(DrawingContext context, double now, double t)
    {
        var (x, y) = _stage != TalkStage.Replay ? (_look.At(now), 0) : _still ? (0, 0) : (Follow.At(t % 6000 / 60), Follow.At(t % 6000 / 60, 1));
        var lids = now > _blink && now < _blink + 160 ? Blink.At((now - _blink) / 1.6) : 1;
        for (var i = 0; i < 2; i++)
            using (context.PushTransform(Matrix.CreateScale(1, lids) * Matrix.CreateTranslation(12 + 29 * i, 12)))
            {
                context.DrawEllipse(Paper, null, default(Point), 12, 12);
                context.DrawEllipse(Ink, null, new Point(x, y), 5.5, 6.5);
            }
    }

    // ---- The pitch (pitch.html), 124 x 86 in 69 x 48 ----

    static readonly IBrush Floor = Paint("#1A1934"), BlueNet = Paint("#243A63"), OrangeNet = Paint("#5C432F"), BlueTail = Paint("#2F67B5"), OrangeTail = Paint("#B9651C");
    static readonly IPen Chalk = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#8A85B8"), .55), 1.5);
    static IPen Wall(string color) => new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse(color)), 2.4, null, PenLineCap.Round, PenLineJoin.Round);
    static readonly IPen Boards = Wall("#8A85B8"), BlueGoal = Wall("#5AA0FF"), OrangeGoal = Wall("#FF9F45");
    static readonly Geometry Field = Geometry.Parse("M-51.2-29.44L-39.68-40.96H39.68L51.2-29.44V29.44L39.68 40.96H-39.68L-51.2 29.44Z"),
        Sides = Geometry.Parse("M-51.2-8.93V-29.44L-39.68-40.96H39.68L51.2-29.44V-8.93M-51.2 8.93V29.44L-39.68 40.96H39.68L51.2 29.44V8.93"),
        Left = Geometry.Parse("M-51.2-8.93H-60V8.93H-51.2"), Right = Geometry.Parse("M51.2-8.93H60V8.93H51.2"),
        Car = Geometry.Parse("M-8-3.4Q-8-5-6.2-5H1.5Q8-4.6 8-1.6V1.6Q8 4.6 1.5 5H-6.2Q-8 5-8 3.4Z"),
        Play = Geometry.Parse("M2.5 2.5L9.5 6.5L2.5 10.5Z");

    static void Pitch(DrawingContext context, double p)
    {
        const double k = 69 / 124.0;
        using (context.PushTransform(Matrix.CreateTranslation(62, 43) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(0, (48 - 86 * k) / 2)))
        {
            context.DrawGeometry(Floor, null, Field);
            context.DrawRectangle(BlueNet, null, new Rect(-60, -8.93, 8.8, 17.86));
            context.DrawRectangle(OrangeNet, null, new Rect(51.2, -8.93, 8.8, 17.86));
            using (context.PushOpacity(Goal.At(p))) context.DrawRectangle(Blue, null, new Rect(51.2, -8.93, 8.8, 17.86));
            context.DrawLine(Chalk, new(0, -40.96), new(0, 40.96));
            context.DrawEllipse(null, Chalk, default(Point), 9.5, 9.5);
            context.DrawGeometry(null, Boards, Sides);
            context.DrawGeometry(null, BlueGoal, Left);
            context.DrawGeometry(null, OrangeGoal, Right);
            using (context.PushOpacity(Cars.At(p)))
                foreach (var (way, body, tail) in ((Keyframes, IBrush, IBrush)[])[(BlueCar, Blue, BlueTail), (OrangeCar, Orange, OrangeTail)])
                    using (context.PushTransform(Matrix.CreateRotation(way.At(p, 2) * Math.PI / 180) * Matrix.CreateTranslation(way.At(p), way.At(p, 1))))
                    {
                        context.DrawGeometry(body, null, Car);
                        context.DrawRectangle(Room, null, new Rect(-4.6, -3.3, 6.4, 6.6), 1.8, 1.8);
                        context.DrawRectangle(tail, null, new Rect(-8, -5, 2, 10), 1, 1);
                    }
            var r = 4.5 * Ball.At(p, 2);
            using (context.PushOpacity(Ball.At(p, 3))) context.DrawEllipse(Paper, null, new Point(Ball.At(p), Ball.At(p, 1)), r, r);
        }
    }

    // ---- The player under it (player.html), 69 x 13 ----

    static readonly IBrush Track = Paint("#3A3668");
    static readonly IPen PlayLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#FFF9F2")), 2, null, PenLineCap.Flat, PenLineJoin.Round);

    static void Player(DrawingContext context, double p)
    {
        static Matrix About(double scale) => Matrix.CreateTranslation(-5.5, -6.5) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(5.5, 6.5);
        context.DrawRectangle(Track, null, new Rect(16, 5, 52, 3), 1.5, 1.5);
        using (context.PushOpacity(Fill.At(p, 1)))
        using (context.PushTransform(Matrix.CreateTranslation(-16, 0) * Matrix.CreateScale(Fill.At(p), 1) * Matrix.CreateTranslation(16, 0)))
            context.DrawRectangle(Shell, null, new Rect(16, 5, 52, 3), 1.5, 1.5);
        context.DrawRectangle(Paper, null, new Rect(56.1, 3, 1.4, 7), .7, .7);
        using (context.PushOpacity(Plays.At(p, 1)))
        using (context.PushTransform(About(Plays.At(p))))
            context.DrawGeometry(Paper, PlayLine, Play);
        using (context.PushOpacity(Pauses.At(p, 1)))
        using (context.PushTransform(About(Pauses.At(p))))
        {
            context.DrawRectangle(Paper, null, new Rect(1, 1.5, 3.4, 10), 1.2, 1.2);
            context.DrawRectangle(Paper, null, new Rect(6.6, 1.5, 3.4, 10), 1.2, 1.2);
        }
    }

    // ---- The keyframes, as they are on the page ----

    static readonly Keyframes Hop = new(1, [0, 0, 25, -8, 55, 0, 100, 0], Keyframes.Css), Blink = new(1, [0, 1, 50, .1, 100, 1], Keyframes.Css),
        Goal = new(1, [0, 0, 64.33, 0, 66.33, 1, 72.83, 1, 81.17, 0, 100, 0]), Cars = new(1, [0, 1, 81.67, 1, 86.67, 0, 90, 0, 95, 1, 100, 1]),
        Plays = new(2, [0, 1, 1, 3.83, 1, 1, 5.5, .8, 1, 5.83, .8, 0, 81.67, 1, 0, 82.5, 1, 1, 100, 1, 1]),
        Pauses = new(2, [0, .8, 0, 5.5, .8, 0, 5.83, .8, 1, 7.5, 1, 1, 81.67, 1, 1, 82.5, 1, 0, 100, 1, 0]),
        Fill = new(2, [0, 0, 1, 5.83, 0, 1, 81.67, 1, 1, 86.67, 1, 0, 86.68, 0, 0, 88.33, 0, 1, 100, 0, 1]);

    /// <summary>The pupils follow the ball.</summary>
    static readonly Keyframes Follow = new(2, [0, 2, 0, 17, 2, 0, 31, 3.6, 2.2, 34, 3.6, 2.2, 42, 5, .4, 51, 4.4, 3.6, 58, 4.3, 1.8, 65, 5.6, -.4, 86, 5.6, -.4, 94, 2, 0, 100, 2, 0]);

    /// <summary>Percent, x, y, scale, opacity.</summary>
    static readonly Keyframes Ball = new(4,
    [
        0, 0, 0, 1, 1,  17.5, 0, 0, 1, 1,  20.83, 7.7, 8.5, 1, 1,  24.17, 13.8, 15.2, 1, 1,  27.08, 17.7, 19.5, 1, 1,  29.58, 19.6, 21.6, 1, 1,  32.92, 20, 22, 1, 1,
        34.17, 20, 22, 1, 1,  42.08, 42.7, 3.5, 1, 1,  42.92, 42.4, 6, 1, 1,  51.25, 36.4, 36.2, 1, 1,  51.67, 36.1, 35, 1, 1,  53.33, 34.8, 28.4, 1, 1,  55, 33.7, 23.2, 1, 1,
        56.67, 33, 19.6, 1, 1,  57.92, 32.7, 18.2, 1, 1,  58.33, 32.7, 18, 1, 1,  60, 40.5, 9.9, 1, 1,  61.67, 46.8, 3.3, 1, 1,  63.33, 51.4, -1.4, 1, 1,  64.58, 53.4, -3.5, 1, 1,
        65.42, 53.9, -4, 1, 1,  70.33, 53.9, -4, 1.5, 0,  88.33, 53.9, -4, 1.5, 0,  88.35, 0, 0, 0.4, 0,  90, 0, 0, 0.4, 0,  95, 0, 0, 1, 1,  100, 0, 0, 1, 1
    ]);

    /// <summary>Percent, x, y, degrees.</summary>
    static readonly Keyframes BlueCar = new(3,
    [
        0, -25.6, 20.5, -38.8,  7.08, -25.2, 20.2, -38.8,  10.42, -22.4, 17.9, -38.8,  14.17, -16.7, 13.3, -40.2,  16.25, -12.7, 9.9, -39.6,  17.08, -10.8, 8.4, -33.9,  17.5, -9.8, 7.8, -26.7,
        20, -9.5, 7.7, -24.3,  20.83, -8.7, 7.4, -15.2,  21.67, -7.4, 7.2, 5.9,  22.5, -5.8, 7.8, 28.3,  23.75, -3.4, 9.8, 48.5,  25.42, -0.8, 14.2, 71.3,  26.25, -0.1, 16.8, 76,
        28.33, 1.7, 23.4, 72.8,  30, 4, 27.7, 48.5,  31.25, 6.2, 29.7, 35.3,  32.5, 8.2, 30.6, 9.6,  33.33, 9, 30.6, 0.6,  35.83, 10.8, 30.4, -8.2,  42.08, 15, 29.6, -13.5,
        47.5, 16.5, 29.2, -13.6,  51.67, 18, 28.8, -13.4,  56.67, 22.2, 27.7, -18.6,  58.33, 24, 27, -28.4,  60.42, 25.9, 25.5, -47.6,  62.08, 26.9, 24.2, -50.6,  66.25, 28.9, 21.9, -48.2,
        70, 29.5, 21.3, -48.4,  88.33, 29.5, 21.3, -48.4,  88.35, -25.6, 20.5, -38.8,  100, -25.6, 20.5, -38.8
    ]),
    OrangeCar = new(3,
    [
        0, 25.6, -20.5, 141.2,  7.08, 25.2, -20.2, 141.2,  10.42, 22.4, -17.9, 141.2,  14.17, 16.7, -13.3, 139.8,  16.25, 12.7, -9.9, 140.4,  17.08, 10.8, -8.4, 146.1,  17.5, 9.8, -7.8, 153.4,
        19.58, 9.7, -7.8, 154.3,  20.83, 8.7, -7.4, 165.4,  21.67, 7.5, -7.2, 183.4,  22.92, 5.4, -8.1, 215,  24.58, 2.9, -11.2, 247.6,  25.42, 2.4, -13.6, 269.1,  26.67, 3.1, -17.6, 293.5,
        27.5, 4.9, -19.9, 319.6,  28.75, 9.3, -22.1, 344.4,  30, 13.5, -22.8, 356.8,  33.33, 23.7, -22.5, 363.5,  35.83, 31.4, -21.8, 368.8,  37.5, 36.3, -20.5, 384.1,  39.58, 41.3, -16.7, 409.1,
        41.25, 43.9, -12.3, 430.8,  42.92, 44.9, -7, 447.7,  45, 44.8, -0.2, 450.6,  48.33, 45, 9.1, 447.9,  51.67, 45.2, 16.3, 449.1,  54.58, 45.3, 20.6, 449.6,  57.08, 45.3, 22.4, 449.6,
        60, 45.3, 22.5, 449.6,  88.33, 45.3, 22.5, 449.6,  88.35, 25.6, -20.5, 141.2,  100, 25.6, -20.5, 141.2
    ]);
}
