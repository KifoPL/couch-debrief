using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>
/// The header John: plays the clips of <see cref="JohnDirector"/> on the couch scene, with the springs and the eyes following
/// the cursor while he sits idle. Runs only while it shows itself and its window is shown, not minimised and in front (active): a frame timer
/// behind a game costs it frames, so with Rocket League in front John holds still. While the game runs, or with motion off
/// (Windows animations off, or <see cref="MainWindow.Motion"/> false), it draws the held pose of the current state and never starts a timer.
/// In the background it draws <see cref="JohnRest"/>'s resting still once instead, so the app reads as paused, not frozen.
/// </summary>
public sealed class JohnView : Control
{
    /// <summary>The reaction clip of John's state (watching, notes, roast-gentle/honest/savage, proud), null while idle.</summary>
    public static readonly StyledProperty<string?> ReactionProperty = AvaloniaProperty.Register<JohnView, string?>(nameof(Reaction));
    /// <summary>The days-off mood: he starts idle asleep.</summary>
    public static readonly StyledProperty<bool> AsleepProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(Asleep));
    public static readonly StyledProperty<CoachTone> ToneProperty = AvaloniaProperty.Register<JohnView, CoachTone>(nameof(Tone), CoachTone.Honest);
    /// <summary>Which coach the rig draws: she adds lashes, they freckles; every clip plays the same.</summary>
    public static readonly StyledProperty<CoachVariant> VariantProperty = AvaloniaProperty.Register<JohnView, CoachVariant>(nameof(Variant));

    public static readonly StyledProperty<bool> GameRunningProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(GameRunning));

    public string? Reaction { get => GetValue(ReactionProperty); set => SetValue(ReactionProperty, value); }
    public bool Asleep { get => GetValue(AsleepProperty); set => SetValue(AsleepProperty, value); }
    public CoachTone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public CoachVariant Variant { get => GetValue(VariantProperty); set => SetValue(VariantProperty, value); }
    public bool GameRunning { get => GetValue(GameRunningProperty); set => SetValue(GameRunningProperty, value); }

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly Stopwatch _clock = new();
    readonly JohnSim _sim = new();
    JohnDirector? _director;
    JohnFrame? _frame;
    Window? _window;
    double _now, _acc, _lastMove = double.NegativeInfinity, _lastTick;
    Point _cursor;

    /// <summary>The frame timer runs (only while he and his window show, not minimised, in front, with motion on and no game running).</summary>
    public bool Animating => _timer.IsEnabled;
    /// <summary>The frame on screen.</summary>
    public JohnFrame? Frame => _frame;
    /// <summary>What he is playing now; null while he holds still.</summary>
    public JohnDirector? Director => _director;
    /// <summary>The window is in the background (inactive, hidden or minimised): he holds the resting still.</summary>
    public bool Resting { get; private set; }

    public JohnView()
    {
        ClipToBounds = true;
        _timer.Tick += (_, _) => Tick();
    }

    static JohnView()
    {
        AffectsRender<JohnView>(ToneProperty, VariantProperty);
        ReactionProperty.Changed.AddClassHandler<JohnView>((v, _) =>
        {
            if (v._director is { } d) d.Target = v.Reaction;
            else v.Restart();
        });
        AsleepProperty.Changed.AddClassHandler<JohnView>((v, _) => { if (v._director is null) v.Restart(); });
        GameRunningProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Restart());
        IsVisibleProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Restart());
    }

    protected override Size MeasureOverride(Size availableSize) => new(168, 126);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null) { Restart(); return; }
        _window.PropertyChanged += OnWindowChanged;
        _window.AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window.AddHandler(PointerExitedEvent, OnPointerLeft, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        if (_window is { } w)
        {
            w.PropertyChanged -= OnWindowChanged;
            w.RemoveHandler(PointerMovedEvent, OnPointerMoved);
            w.RemoveHandler(PointerExitedEvent, OnPointerLeft);
        }
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty || e.Property == WindowBase.IsActiveProperty) Restart();
    }

    bool InFront => _window is { IsVisible: true, IsActive: true } w && w.WindowState != WindowState.Minimized;
    bool ShouldRun => MainWindow.Motion && IsVisible && InFront && !GameRunning;

    /// <summary>Back to the start of the current state: on show, on motion changes, and while static on every state change.</summary>
    void Restart()
    {
        var run = ShouldRun;
        if (run && _timer.IsEnabled) return; // already playing: state changes go through the director
        _timer.Stop();
        if (!run)
        {
            _director = null;
            if (_window is not null && !InFront)
            {
                if (Resting) return; // already drawn: state changes while away cost nothing
                Resting = true;
                _frame = JohnRest.Frame;
                InvalidateVisual();
                return;
            }
            Resting = false;
            var held = JohnDirector.Held(Reaction, Asleep);
            _sim.Reset(JohnRig.Targets(held, 0, default)); // springs at rest: no lag, no sway
            _frame = new(held, _sim.Snapshot(), false, Reaction is { } r ? JohnClips.Get(r).Attach : null);
            InvalidateVisual();
            return;
        }
        Resting = false;
        _director = new JohnDirector(Reaction, Asleep);
        _sim.Reset(JohnRig.Targets(_director.Current(), 0, default));
        _now = _acc = 0;
        _lastMove = double.NegativeInfinity;
        _clock.Restart();
        _lastTick = 0;
        Capture();
        _timer.Start();
    }

    void Tick()
    {
        if (_director is null) return;
        var elapsed = _clock.Elapsed.TotalMilliseconds;
        _acc += Math.Min(100, elapsed - _lastTick); // a stalled UI thread never fast-forwards more than 100 ms
        _lastTick = elapsed;
        Advance(0);
    }

    /// <summary>Steps the director and springs at the fixed 120 Hz rate through <paramref name="ms"/> plus any time owed.</summary>
    public void Advance(double ms)
    {
        if (_director is not { } d) return;
        _acc += ms;
        while (_acc >= JohnSim.Dt)
        {
            _acc -= JohnSim.Dt;
            _now += JohnSim.Dt;
            d.Advance(JohnSim.Dt);
            _sim.Step(JohnRig.Targets(d.Current(), LookW(), _cursor));
        }
        Capture();
    }

    /// <summary>1 while the cursor moved in the last second, easing to 0 over 550 ms after that; 0 unless he sits awake.</summary>
    double LookW()
    {
        if (_director is not { FollowsCursor: true }) return 0;
        var since = _now - _lastMove;
        if (since < 1000) return 1;
        var u = Math.Min(1, (since - 1000) / 550);
        return 1 - Ease.ByName["io"](u);
    }

    void Capture()
    {
        var d = _director!;
        var pose = d.Current();
        var p = _sim.P;
        var look = pose["look"];
        bool Off(double[] cap) => Math.Abs(cap[0] - look[0]) + Math.Abs(cap[1] - look[1]) > .5;
        var tracking = d.FollowsCursor && (LookW() > 0 || Off(p[3]) || Off(p[4]));
        _frame = new(pose, _sim.Snapshot(), tracking, d.Clip.Attach);
        InvalidateVisual();
    }

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var k = Scale();
        _cursor = new(JohnRig.Stage.X + (at.X - k.Dx) / k.K, JohnRig.Stage.Y + (at.Y - k.Dy) / k.K);
        _lastMove = _now;
        if (_director is not { } d) return;
        d.Poke();
        if (new Rect(Bounds.Size).Contains(at)) d.Wake();
    }

    void OnPointerLeft(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(e.Source, _window)) _lastMove = Math.Min(_lastMove, _now - 1000); // the eyes drift back now
    }

    (double K, double Dx, double Dy) Scale()
    {
        var k = Math.Min(Bounds.Width / JohnRig.Stage.Width, Bounds.Height / JohnRig.Stage.Height);
        return (k, (Bounds.Width - JohnRig.Stage.Width * k) / 2, (Bounds.Height - JohnRig.Stage.Height * k) / 2);
    }

    public override void Render(DrawingContext context)
    {
        if (_frame is null || Bounds.Width <= 0) return;
        var (k, dx, dy) = Scale();
        using (context.PushTransform(Matrix.CreateTranslation(-JohnRig.Stage.X, -JohnRig.Stage.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(dx, dy)))
        {
            JohnRig.Draw(context, _frame, Tone, Variant);
            if (Resting) JohnRest.DrawPause(context);
        }
    }
}
