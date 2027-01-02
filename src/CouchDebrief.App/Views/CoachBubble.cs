using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.John;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

/// <summary>
/// The inside of a bubble of the coach. Before his words it holds a drawing (<see cref="BubbleArt"/>): his eyes, the replay he watches, or the three dots;
/// then his words come in (<see cref="JohnWords"/>). It changes its size smoothly between them, and never goes past the new size.
/// It asks for frames only while something in it moves, the view is in sight and animations are on; else each stage is a still picture and the words are there.
/// </summary>
public sealed class CoachBubble : Decorator, IFramed
{
    /// <summary>A replay is often read in less than a second: the pitch stays this long, unless there is something to say. Nothing waits for it but the picture.</summary>
    const double PitchStays = 2500;
    const double TurnMs = 600, Pull = 18, GlanceEvery = 4000;

    readonly BubbleArt _art = new();
    TalkView? _view;
    TalkItem? _item;
    FrameClock? _clock;
    JohnWords? _words;
    ITimer? _alarm;

    TalkStage _stage;
    double _since, _last, _turnedAt;
    /// <summary>It is, or a moment ago was, more than words that are simply there, so its size changes smoothly.</summary>
    bool _alive;
    bool _placed, _turned, _live, _had;
    Size _size, _goal, _room;
    Size? _from;
    Vector _speed;

    public CoachBubble() => VisualChildren.Add(_art);

    /// <summary>The stage on screen.</summary>
    internal TalkStage Stage => _stage;
    /// <summary>The coach is at the keyboard for this bubble.</summary>
    internal bool Typing { get; private set; }
    /// <summary>The one he works on: there is at most one.</summary>
    internal bool Live => _item is { Waits: true };
    internal BubbleArt Art => _art;

    bool Moves => _view is { Moves: true } && IsEffectivelyVisible;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _view = this.FindAncestorOfType<TalkView>();
        _clock = TopLevel.GetTopLevel(this) is Window w ? FrameClock.Of(w) : null;
        _view?.Bubbles.Add(this);
        Follow(DataContext as TalkItem);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        var view = _view;
        Follow(null);
        _clock?.Remove(this);
        _view?.Bubbles.Remove(this);
        (_view, _clock, _placed) = (null, null, false);
        view?.Busy();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_view is not null) Follow(DataContext as TalkItem);
    }

    void Follow(TalkItem? item)
    {
        if (item == _item) return;
        if (_item is not null) _item.PropertyChanged -= OnItem;
        _item?.Typing = false;
        _alarm?.Dispose();
        _alarm = null;
        _words?.Settle();
        (_item, _stage, _alive, _placed, _live, Typing) = (item, TalkStage.None, false, false, false, false);
        if (item is null) return;
        item.PropertyChanged += OnItem;
        _had = item.HasText;
        Update();
    }

    void OnItem(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TalkItem.Stage) or nameof(TalkItem.Text) or nameof(TalkItem.Note)) Update();
    }

    /// <summary>His words, on the page from its first layout on.</summary>
    internal void Take(JohnWords words)
    {
        _words = words;
        Update();
    }

    /// <summary>The window or the view came into sight, or went out of it.</summary>
    internal void Sight()
    {
        if (!Moves) { Still(); return; }
        if (_art.IsVisible) _art.Turn(_stage, true, fades: false);
        if (_stage == TalkStage.Eyes) Ring(GlanceEvery);
        Update();
    }

    /// <summary>Brings the picture in line with what the conversation says.</summary>
    void Update()
    {
        if (_item is not { } item) return;
        var now = FrameClock.Now;
        var said = item.HasText && item.Stage != TalkStage.Eyes;
        var to = said ? TalkStage.None : item.Stage;
        if (_stage == TalkStage.Replay && to == TalkStage.Dots && _since + PitchStays - now is > 0 and var left)
        {
            to = TalkStage.Replay;
            Ring(left);
        }

        // Words that come while he is on them come in one after another; what was there before stays.
        if (_words is { Live: false } words && Moves && said && (_stage != TalkStage.None || item.Works)) words.Begin(_stage == TalkStage.None && _had ? words.Count : 0);
        else if (!said) _words?.Settle();
        (_had, _alive) = (said, _alive || item.Works);

        var turns = to != _stage;
        if (turns)
        {
            if (_placed) (_from, _turnedAt, _turned) = (said ? null : _size, now, true); // words take the room they need at once
            else if (to == TalkStage.Replay) _art.Turn(TalkStage.Eyes, Moves, fades: false); // his eyes were there already, or come first
            _art.Turn(to, Moves, fades: _placed || to == TalkStage.Replay);
            (_stage, _since) = (to, now);
            InvalidateMeasure();
            if (to == TalkStage.Eyes) Ring(GlanceEvery);
        }
        AutomationProperties.SetName(_art, item.Waits || Child is null ? item.Note : ""); // the eyes in his usual line have that line
        AutomationProperties.SetLiveSetting(_art, item.Waits ? AutomationLiveSetting.Polite : AutomationLiveSetting.Off);
        Busy();
        if (turns || _alive || _words is { Live: true }) Run(); // a finished bubble, as in a session that is opened, asks for no frame at all
    }

    void Busy()
    {
        var typing = _stage == TalkStage.Dots || _item is { HasText: true } item && (item.Works || _words is { Coming: true });
        if (Typing == typing && _live == Live) return;
        (Typing, _live) = (typing, Live);
        _item?.Typing = typing;
        _view?.Busy();
    }

    /// <summary>One alarm, for the next look to the side or the end of the pitch; no frames until then.</summary>
    void Ring(double ms)
    {
        _alarm ??= FrameClock.Time.CreateTimer(_ => Dispatcher.UIThread.Post(Rang), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _alarm.Change(TimeSpan.FromMilliseconds(Math.Ceiling(ms)), Timeout.InfiniteTimeSpan);
    }

    void Rang()
    {
        if (_item is null) return;
        if (_stage != TalkStage.Eyes) { Update(); return; }
        if (!Moves) return; // it goes on when it is in sight again
        _art.Glance();
        Ring(GlanceEvery);
        Run();
    }

    void Run()
    {
        if (!Moves || _clock is null) return;
        _last = FrameClock.Now;
        _clock.Add(this);
    }

    /// <summary>Everything at its place at once, and complete.</summary>
    void Still()
    {
        _clock?.Remove(this);
        _words?.Settle();
        _art.Turn(_stage, false, fades: false);
        (_from, _speed, ClipToBounds) = (null, default, false);
        if (_size != _goal) { _size = _goal; InvalidateMeasure(); }
        Busy();
    }

    void IFramed.Tick()
    {
        if (!Moves) { Still(); return; }
        var now = FrameClock.Now;
        var seconds = Math.Clamp((now - _last) / 1000, 0, .033); // a stalled UI thread does not jump
        _last = now;
        var busy = _words?.Step(seconds) == true;
        busy |= Grow(now, seconds);
        busy |= _art.Tick();
        if (!busy) _clock?.Remove(this);
        if (!busy && _item is { Works: false }) { _words?.Settle(); _alive = false; }
        Busy();
    }

    /// <summary>The next size: along a curve to another stage, and after the words without ever going past.</summary>
    bool Grow(double now, double seconds)
    {
        if (_size == _goal && _from is null) return false;
        var was = _size;
        if (_from is { } from)
        {
            var u = Keyframes.Turn.Ease(Math.Min(1, (now - _turnedAt) / TurnMs));
            _size = new(from.Width + (_goal.Width - from.Width) * u, from.Height + (_goal.Height - from.Height) * u);
            if (seconds > 0) _speed = new Vector(_size.Width - was.Width, _size.Height - was.Height) / seconds;
            if (now >= _turnedAt + TurnMs) _from = null;
        }
        else
        {
            var left = new Vector(_goal.Width - _size.Width, _goal.Height - _size.Height);
            _speed += (left * (Pull * Pull) - _speed * (2 * Pull)) * seconds;
            _size = new(Math.Max(0, _size.Width + _speed.X * seconds), Math.Max(0, _size.Height + _speed.Y * seconds));
            if (left.Length < .3 && _speed.Length < 6) _size = _goal;
        }
        if (_size == _goal && _from is null) _speed = default;
        ClipToBounds = _from is not null && _stage == TalkStage.None; // an error line is uncovered, it does not stick out
        if (_size != was) InvalidateMeasure();
        return true;
    }

    /// <summary>The bubble in this stage: what is in it, and the drawing under that.</summary>
    Size Natural(TalkStage stage)
    {
        var said = Child?.DesiredSize ?? default;
        var art = BubbleArt.SizeOf(stage);
        return new(Math.Max(said.Width, art.Width), said.Height + (stage == TalkStage.Eyes && said.Height > 0 ? 10 : 0) + art.Height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(availableSize);
        _art.Measure(availableSize);
        var goal = Natural(_stage);
        if (!_placed && _stage == TalkStage.Replay && Moves) (_size, _from, _turnedAt) = (Natural(TalkStage.Eyes), Natural(TalkStage.Eyes), FrameClock.Now);
        else if (!_placed || !_alive || !Moves || _room.Width != availableSize.Width) (_size, _from, _speed) = (goal, null, default);
        else if (goal != _goal && !_turned) _from = null; // it follows from here, as fast as it is going
        (_goal, _room, _placed, _turned) = (goal, availableSize, true, false);
        if (_size != _goal) Run();
        return new(Math.Min(_size.Width, availableSize.Width), _size.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            // Words that come in are in the lines of the complete text, so they have its full width from the start.
            var width = _words is { Live: true } && double.IsFinite(_room.Width) ? _room.Width : child.DesiredSize.Width;
            child.Arrange(new(0, 0, Math.Max(width, finalSize.Width), Math.Max(child.DesiredSize.Height, finalSize.Height)));
        }
        var art = BubbleArt.SizeOf(TalkStage.Replay);
        _art.Arrange(new(0, finalSize.Height - art.Height, art.Width, art.Height));
        return finalSize;
    }
}
