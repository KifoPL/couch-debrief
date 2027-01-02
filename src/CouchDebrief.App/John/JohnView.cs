using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.App.John;

/// <summary>
/// A moving coach: plays the clips of <see cref="JohnDirector"/> in one <see cref="Scene"/>, with the springs and the eyes following
/// the cursor while idle. Runs only while it shows itself and its window is shown, not minimised and in front (active): a frame timer
/// behind a game costs it frames, so with Rocket League in front the coach holds still. While the game runs, or with motion off
/// (Windows animations off, or <see cref="MainWindow.Motion"/> false), it draws the held pose of the current state and never asks for frames.
/// In the background the couch shows <see cref="JohnRest"/>'s resting still, so the app reads as paused, not frozen; a tile stops where it is.
/// All coaches of a window share one <see cref="FrameClock"/>.
/// </summary>
public sealed class JohnView : Control, IFramed
{
    /// <summary>The reaction clip of the state (watching, notes, win, laugh, loss), null while idle.</summary>
    public static readonly StyledProperty<string?> ReactionProperty = AvaloniaProperty.Register<JohnView, string?>(nameof(Reaction));
    /// <summary>The days-off mood: starts idle asleep.</summary>
    public static readonly StyledProperty<bool> AsleepProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(Asleep));
    public static readonly StyledProperty<CoachId> CoachProperty = AvaloniaProperty.Register<JohnView, CoachId>(nameof(Coach));
    public static readonly StyledProperty<Scene> SceneProperty = AvaloniaProperty.Register<JohnView, Scene>(nameof(Scene));
    /// <summary>On a tile: this coach is the picked one and celebrates.</summary>
    public static readonly StyledProperty<bool> PickedProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(Picked));
    /// <summary>On a tile: how far into idle (ms) it starts.</summary>
    public static readonly StyledProperty<double> StartAtProperty = AvaloniaProperty.Register<JohnView, double>(nameof(StartAt));

    /// <summary>He writes: a small keyboard is on his lap. It moves on its own, also while he holds still.</summary>
    public static readonly StyledProperty<bool> TypingProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(Typing));
    public static readonly StyledProperty<bool> GameRunningProperty = AvaloniaProperty.Register<JohnView, bool>(nameof(GameRunning));

    public string? Reaction { get => GetValue(ReactionProperty); set => SetValue(ReactionProperty, value); }
    public bool Asleep { get => GetValue(AsleepProperty); set => SetValue(AsleepProperty, value); }
    public CoachId Coach { get => GetValue(CoachProperty); set => SetValue(CoachProperty, value); }
    public Scene Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public bool Picked { get => GetValue(PickedProperty); set => SetValue(PickedProperty, value); }
    public double StartAt { get => GetValue(StartAtProperty); set => SetValue(StartAtProperty, value); }
    public bool Typing { get => GetValue(TypingProperty); set => SetValue(TypingProperty, value); }
    public bool GameRunning { get => GetValue(GameRunningProperty); set => SetValue(GameRunningProperty, value); }

    FrameClock? _ticks;
    CoachKeys? _keys;
    readonly Stopwatch _clock = new();
    readonly JohnSim _sim = new();
    JohnDirector? _director;
    JohnFrame? _frame;
    Window? _window;
    RadioButton? _tile;
    bool _over;
    double _now, _acc, _lastMove = double.NegativeInfinity, _lastTick;
    Point _cursor;

    /// <summary>The frame timer runs (only while he and his window show, not minimised, in front, with motion on and no game running).</summary>
    public bool Animating { get; private set; }
    /// <summary>The frame on screen.</summary>
    public JohnFrame? Frame => _frame;
    /// <summary>What he is playing now; null while he holds still.</summary>
    public JohnDirector? Director => _director;
    /// <summary>The window is in the background (inactive, hidden or minimised): he holds the resting still.</summary>
    public bool Resting { get; private set; }

    public JohnView()
    {
        ClipToBounds = false; // Render clips: hair and hearts of the other coaches reach a little above the couch scene
    }

    static JohnView()
    {
        ReactionProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Retarget());
        PickedProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Retarget());
        CoachProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Restart(fresh: true));
        AsleepProperty.Changed.AddClassHandler<JohnView>((v, _) => { if (v._director is null) v.Restart(); });
        GameRunningProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Restart());
        IsVisibleProperty.Changed.AddClassHandler<JohnView>((v, _) => { v.Restart(); v._keys?.Sight(); });
        TypingProperty.Changed.AddClassHandler<JohnView>((v, _) => v.Type());
    }

    void Type()
    {
        if (_keys is null) VisualChildren.Add(_keys = new CoachKeys()); // most coaches never type: the tiles in Settings
        _keys.Show(Typing);
        if (Reaction == "notes" || !InFront) Retarget();
    }

    protected override Size MeasureOverride(Size availableSize) => Scene == Scene.Couch ? new(168, 126) : new(124, 124);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null) { Restart(); return; }
        _ticks = FrameClock.Of(_window);
        _tile = this.FindAncestorOfType<RadioButton>();
        _window.PropertyChanged += OnWindowChanged;
        _window.AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window.AddHandler(PointerExitedEvent, OnPointerLeft, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Stop();
        if (_window is { } w)
        {
            w.PropertyChanged -= OnWindowChanged;
            w.RemoveHandler(PointerMovedEvent, OnPointerMoved);
            w.RemoveHandler(PointerExitedEvent, OnPointerLeft);
        }
        (_window, _ticks, _tile, _over) = (null, null, null, false);
        base.OnDetachedFromVisualTree(e);
    }

    void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty || e.Property == WindowBase.IsActiveProperty) { Restart(); _keys?.Sight(); }
    }

    bool InFront => _window is { IsVisible: true, IsActive: true } w && w.WindowState != WindowState.Minimized;
    bool ShouldRun => MainWindow.Motion && IsVisible && InFront && !GameRunning;

    /// <summary>What to play besides idle. At the keyboard he has no notepad: it is in the same place.</summary>
    internal string? Target => Scene switch { Scene.Couch => Typing && Reaction == "notes" ? "watching" : Reaction, Scene.Tile when Picked => "win", _ => null };

    void Retarget()
    {
        if (_director is { } d) d.Target = Target;
        if (!Animating) Restart();
    }

    void Stop()
    {
        Animating = false;
        _ticks?.Remove(this);
    }

    /// <summary>Back to the start of the current state: on show, on motion changes, for another coach, and while static on every state change.</summary>
    void Restart(bool fresh = false)
    {
        var run = ShouldRun;
        if (run && Animating && !fresh) return; // already playing: state changes go through the director
        Stop();
        if (!run)
        {
            var away = _window is not null && !InFront;
            if (away && Scene != Scene.Couch && _director is not null && !fresh) return; // stops where it is and goes on from there
            _director = null;
            if (away && Scene == Scene.Couch && !Typing) // not at rest while he writes
            {
                if (Resting && !fresh) return; // already drawn: state changes while away cost nothing
                Resting = true;
                _frame = JohnRest.Frame(Coach);
                InvalidateVisual();
                return;
            }
            Resting = false;
            _frame = JohnRest.Still(JohnDirector.Held(Coach, Target, Asleep), Target is { } r ? JohnClips.Of(Coach).Get(r) : null, Scene);
            InvalidateVisual();
            return;
        }
        Resting = false;
        if (_director is null || fresh)
        {
            _director = Scene == Scene.Couch ? new(Coach, Target, Asleep) : JohnDirector.OnTile(Coach, Target, StartAt);
            _sim.Reset(JohnRig.Targets(_director.Current(), 0, default, Scene));
            _now = 0;
            _lastMove = double.NegativeInfinity;
        }
        _acc = 0;
        _clock.Restart();
        _lastTick = 0;
        Capture();
        Animating = true;
        _ticks!.Add(this);
    }

    void IFramed.Tick()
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
            _sim.Step(JohnRig.Targets(d.Current(), LookW(), _cursor, Scene));
        }
        Capture();
    }

    /// <summary>1 while the cursor moved in the last second, easing to 0 over 550 ms after that; 0 unless awake and idle. On a tile: while the cursor is over it.</summary>
    double LookW()
    {
        if (_director is not { FollowsCursor: true }) return 0;
        if (Scene != Scene.Couch) return _over ? 1 : 0;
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
        _frame = new(pose, _sim.Snapshot(), tracking, d.Clip, d.T % d.Clip.Duration);
        InvalidateVisual();
    }

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        var k = Scale();
        var stage = JohnRig.StageOf(Scene);
        _cursor = new(stage.X + (at.X - k.Dx) / k.K, stage.Y + (at.Y - k.Dy) / k.K);
        _over = _tile is { } t && new Rect(t.Bounds.Size).Contains(e.GetPosition(t));
        _lastMove = _now;
        if (_director is not { } d) return;
        d.Poke();
        if (new Rect(Bounds.Size).Contains(at)) d.Wake();
    }

    void OnPointerLeft(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Source, _window)) return;
        _over = false;
        _lastMove = Math.Min(_lastMove, _now - 1000); // the eyes drift back now
    }

    (double K, double Dx, double Dy) Scale()
    {
        var stage = JohnRig.StageOf(Scene);
        var k = Math.Min(Bounds.Width / stage.Width, Bounds.Height / stage.Height);
        return (k, (Bounds.Width - stage.Width * k) / 2, (Bounds.Height - stage.Height * k) / 2);
    }

    public override void Render(DrawingContext context)
    {
        if (_frame is null || Bounds.Width <= 0) return;
        var stage = JohnRig.StageOf(Scene);
        var (k, dx, dy) = Scale();
        using (context.PushTransform(Matrix.CreateTranslation(-stage.X, -stage.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(dx, dy)))
        using (context.PushClip(JohnRig.Drawn(Scene, Coach)))
        {
            JohnRig.Draw(context, _frame, CoachLook.Of(Coach), Scene);
            if (Resting) JohnRest.DrawPause(context);
        }
    }
}
