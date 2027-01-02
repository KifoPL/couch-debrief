using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using CouchDebrief.App.Views;

namespace CouchDebrief.App.John;

/// <summary>The small keyboard on the coach's lap while he writes, as the approved page has it (keys.html). It is its own control on top of
/// <see cref="JohnView"/>, so a key that goes down never draws the coach again.</summary>
public sealed class CoachKeys : Control, IFramed
{
    const double Loop = 3600, Down = 2.4;

    /// <summary>One key: where it is, its colours, and the moments (ms in the loop) it is pressed.</summary>
    sealed record Key(double X, double Y, double Width, IBrush Cap, IBrush Under, double Hold, double[] Presses)
    {
        /// <summary>Down in 50 ms, held, up again in 90 ms.</summary>
        public double At(double t)
        {
            foreach (var p in Presses)
                if (t > p && t < p + 140 + Hold) return Down * Math.Min(1, Math.Min((t - p) / 50, (p + 140 + Hold - t) / 90));
            return 0;
        }
    }

    static IBrush Paint(string color) => new ImmutableSolidColorBrush(Color.Parse(color));
    static readonly IBrush Base = Paint("#2A2750"), Cap = Paint("#8F89C2"), Under = Paint("#544F8C");

    static readonly Key[] All =
    [
        Plain(1, 1, 2500), Plain(12, 1, 470), Plain(23, 1, 1240), Plain(34, 1, 310, 2760), Plain(45, 1, 660, 1610), new(56, 1, 9, Paint("#FFC531"), Paint("#B9850F"), 0, []),
        Plain(6.5, 14, 1120), Plain(17.5, 14, 150, 3050), Plain(28.5, 14, 1800), Plain(39.5, 14, 430, 2620), Plain(50.5, 14, 1420),
        Plain(1, 27, 1560), new(12, 27, 31, Cap, Under, 70, [880, 2020, 3260]), Plain(45, 27, 2930), new(56, 27, 9, Paint("#FF5B3A"), Paint("#A92D17"), 0, []),
    ];
    static Key Plain(double x, double y, params double[] presses) => new(x, y, 9, Cap, Under, 50, presses);

    readonly double[] _down = new double[All.Length];
    FrameClock? _clock;
    Window? _window;
    Way _fade, _lift;
    double _began;
    bool _on, _lifts;

    /// <summary>How often it was drawn; a test counts.</summary>
    internal int Draws { get; private set; }

    public CoachKeys()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
        IsVisible = false;
    }

    bool Moves => MainWindow.Motion && this.GetVisualParent() is { IsEffectivelyVisible: true } && _window is { IsVisible: true } w && w.WindowState != WindowState.Minimized;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        _clock = _window is null ? null : FrameClock.Of(_window);
        Sight();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _clock?.Remove(this);
        (_clock, _window) = (null, null);
        base.OnDetachedFromVisualTree(e);
    }

    public void Show(bool on)
    {
        if (_on == on) return;
        var now = FrameClock.Now;
        (_fade, _lift) = (new(_fade.At(now), on ? 1 : 0, now, 160, Keyframes.Css), new(_lift.At(now), on ? 1 : 0, now, 450, Keyframes.Lift));
        (_on, _lifts) = (on, true);
        if (on) { _began = now; IsVisible = true; }
        Sight();
    }

    /// <summary>Goes on, or stops as a still picture, as what is around it allows.</summary>
    internal void Sight()
    {
        if (Moves && IsVisible) _clock?.Add(this);
        else Stop();
    }

    void Stop()
    {
        _clock?.Remove(this);
        (_fade, _lift) = (Way.Stays(_on ? 1 : 0), Way.Stays(_on ? 1 : 0));
        (IsVisible, Opacity) = (_on, _on ? 1 : 0); // also in the middle of a fade
        Array.Clear(_down);
        InvalidateVisual();
    }

    void IFramed.Tick()
    {
        var now = FrameClock.Now;
        if (!Moves || !_on && _fade.Over(now)) { Stop(); return; }
        var draw = _lifts;
        _lifts = !_lift.Over(now);
        Opacity = _fade.At(now);
        for (var i = 0; i < All.Length; i++)
        {
            var at = All[i].At((now - _began) % Loop);
            draw |= at != _down[i];
            _down[i] = at;
        }
        if (draw) InvalidateVisual(); // between two presses nothing is drawn
    }

    /// <summary>In the page the coach is 168 px wide, and the couch scene of the app shows the same 512 units.</summary>
    const double Unit = 512 / 168.0, W = .56 * 168, H = 3 + 5 + (W - 12) * 40 / 66;
    static readonly Point Middle = new(.18 * 168 + W / 2, 168 * .95 - H / 2);

    public override void Render(DrawingContext context)
    {
        Draws++;
        var stage = JohnRig.Stage;
        var k = Math.Min(Bounds.Width / stage.Width, Bounds.Height / stage.Height);
        var (dx, dy) = ((Bounds.Width - stage.Width * k) / 2, (Bounds.Height - stage.Height * k) / 2);
        var up = _lift.At(FrameClock.Now);
        var s = .9 + .1 * up;
        var place = Matrix.CreateScale(s, s) * Matrix.CreateRotation(-4 * up * Math.PI / 180) * Matrix.CreateTranslation(Middle.X, Middle.Y + 16 * (1 - up))
                    * Matrix.CreateScale(Unit, Unit) * Matrix.CreateTranslation(-stage.X, -stage.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(dx, dy);
        using (context.PushTransform(place))
        {
            context.DrawRectangle(Base, null, new Rect(-W / 2, -H / 2, W, H), 9, 9);
            var z = (W - 12) / 66;
            using (context.PushTransform(Matrix.CreateScale(z, z) * Matrix.CreateTranslation(6 - W / 2, 5 - H / 2)))
            {
                foreach (var key in All) context.DrawRectangle(key.Under, null, new Rect(key.X, key.Y + Down, key.Width, 8.6), 2.6, 2.6);
                for (var i = 0; i < All.Length; i++) context.DrawRectangle(All[i].Cap, null, new Rect(All[i].X, All[i].Y + _down[i], All[i].Width, 8.4), 2.6, 2.6);
            }
        }
    }
}
