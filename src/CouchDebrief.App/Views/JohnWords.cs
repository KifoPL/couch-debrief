using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using CouchDebrief.App.John;

namespace CouchDebrief.App.Views;

/// <summary>A text block for <see cref="JohnText"/>. A plain one tells a screen reader the text as it is drawn, taken apart into letters and marks, and
/// speaks up at every change of it; this one goes by its automation name.
/// <para>In a <see cref="CoachBubble"/> his words can come in one after another: each slides a little from the side its reading starts on, out of a blur. The text here is the
/// complete one all the time. Only what is drawn of it, and how much room it takes, follows the words that have come, so <see cref="Settle"/> at any moment
/// leaves the whole text. Only a word on its way has a control of its own, and only while it is blurred an effect.</para></summary>
public sealed class JohnWords : TextBlock
{
    /// <summary>A word slides for 600 ms and clears up in 320, both 150 ms after the bubble began to make room.</summary>
    const double Wait = 150, Slides = 600, Clears = 320, From = -14, Blur = 6;

    List<(int Start, int End)> _words = [];
    readonly List<Word> _moving = [];
    int _shown;
    double _due;

    /// <summary>Words come in one after another; false for a text that is simply there.</summary>
    internal bool Live { get; private set; }
    internal int Count => _words.Count;
    /// <summary>Words that wait for their turn.</summary>
    internal int Left => Live ? Count - _shown : 0;
    /// <summary>Some of the words are not there yet, or still on their way.</summary>
    internal bool Coming => Live && (_shown < Count || _moving.Count > 0);

    protected override Type StyleKeyOverride => typeof(TextBlock);
    protected override AutomationPeer OnCreateAutomationPeer() => new NamedPeer(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        this.FindAncestorOfType<CoachBubble>()?.Take(this);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TextProperty) return;
        var text = Text ?? "";
        _words = [];
        for (int i = 0, from = -1; i <= text.Length; i++)
        {
            var space = i == text.Length || char.IsWhiteSpace(text[i]);
            if (!space && from < 0) from = i;
            else if (space && from >= 0) { _words.Add((from, i)); from = -1; }
        }
        if (Live && _shown > Count) Settle(); // another text, not more of this one
        foreach (var w in _moving) w.InvalidateVisual(); // the last word can still get its comma
    }

    /// <summary>From now on words come in one after another; the first <paramref name="there"/> are there already.</summary>
    internal void Begin(int there)
    {
        Settle();
        (Live, _shown, _due) = (true, there, 1);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Everything is there, at its place.</summary>
    internal void Settle()
    {
        if (!Live) return;
        foreach (var w in _moving) VisualChildren.Remove(w);
        _moving.Clear();
        Live = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>The next frame. Words come at the model's pace, at most 40 a second, and faster only to work off a pile in about half a second.</summary>
    internal bool Step(double seconds)
    {
        if (!Live) return false;
        var now = FrameClock.Now;
        foreach (var w in _moving.ToArray())
        {
            if (!w.Step(now)) continue;
            _moving.Remove(w);
            VisualChildren.Remove(w);
            InvalidateVisual();
        }
        var wait = Count - _shown;
        _due = Math.Min(wait > 0 ? 9 : 1, _due + seconds * Math.Max(40, wait / .5));
        if (Math.Min(wait, (int)_due) is > 0 and var n)
        {
            var w = new Word(this, _shown, _shown + n - 1, now); // the words of one frame go together: one blur
            _moving.Add(w);
            VisualChildren.Add(w);
            _shown += n;
            _due -= n;
            InvalidateMeasure(); // and the layout that follows gives it its place
            InvalidateVisual();
        }
        return Coming;
    }

    /// <summary>The room that the words so far take, in the lines of the complete text: a word never changes its line.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var all = base.MeasureOverride(availableSize);
        if (!Live || _shown >= Count) return all;
        if (_shown == 0) return default;
        var room = Place(0, _words[_shown - 1].End);
        return new(Math.Min(all.Width, Math.Ceiling(room.Right)), room.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        foreach (var w in _moving)
        {
            var at = Place(_words[w.First].Start, _words[w.Last].End).Inflate(new Thickness(Edge, 0));
            w.FromRight = Parts(_words[w.First].Start, _words[w.First].End).FirstOrDefault().FromRight;
            w.Measure(at.Size);
            w.Arrange(at);
        }
        return size;
    }

    /// <summary>Letters reach a little over their own width; half a space is free on each side.</summary>
    const double Edge = 2;

    /// <summary>The parts of the lines between two places in the text. Words from right to left can make more than one in a line; those that touch are one.</summary>
    IEnumerable<(TextLine Line, double Top, double Left, double Right, bool FromRight)> Parts(int start, int end)
    {
        double top = 0;
        foreach (var line in TextLayout.TextLines)
        {
            var (from, to) = (line.FirstTextSourceIndex, line.FirstTextSourceIndex + line.Length);
            if (from >= end) yield break;
            if (to > start)
            {
                (double Left, double Right, bool FromRight)? part = null;
                foreach (var b in line.GetTextBounds(Math.Max(from, start), Math.Min(to, end) - Math.Max(from, start)).OrderBy(b => b.Rectangle.Left))
                {
                    if (part is { } p && b.Rectangle.Left > p.Right + 2 * Edge) { yield return (line, top, p.Left, p.Right, p.FromRight); part = null; }
                    part = (part?.Left ?? b.Rectangle.Left, Math.Max(part?.Right ?? 0, b.Rectangle.Right), part?.FromRight ?? b.FlowDirection == FlowDirection.RightToLeft);
                }
                if (part is { } last) yield return (line, top, last.Left, last.Right, last.FromRight);
            }
            top += line.Height;
        }
    }

    Rect Place(int start, int end)
    {
        Rect? all = null;
        foreach (var (line, top, left, right, _) in Parts(start, end))
        {
            var part = new Rect(left, top, right - left, line.Height);
            all = all?.Union(part) ?? part;
        }
        return all ?? default;
    }

    void Draw(DrawingContext context, int start, int end, Point origin)
    {
        foreach (var (line, top, left, right, _) in Parts(start, end))
            using (context.PushClip(new Rect(origin.X + left - Edge, origin.Y + top - line.Height / 2, right - left + 2 * Edge, 2 * line.Height)))
                line.Draw(context, new Point(origin.X + line.Start, origin.Y + top));
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var there = _moving.Count > 0 ? _moving[0].First : _shown;
        if (!Live || there >= Count) base.RenderTextLayout(context, origin);
        else if (there > 0) Draw(context, 0, _words[there - 1].End, origin);
    }

    /// <summary>The words that came in one frame, while they are on their way.</summary>
    sealed class Word : Control
    {
        /// <summary>A spring that hardly goes past its end (3%), at even steps.</summary>
        static readonly double[] Spring = [0, .058, .192, .355, .518, .662, .781, .873, .939, .984, 1.011, 1.025, 1.031, 1.031, 1.028, 1.023, 1.018, 1.013, 1.009, 1.005, 1.003, 1.001, 1, .999, 1];

        readonly JohnWords _all;
        readonly double _born;
        readonly TranslateTransform _slide = new(From, 0);
        public int First { get; }
        public int Last { get; }
        /// <summary>It reads from right to left, so it slides in from the right.</summary>
        public bool FromRight { get; set; }

        public Word(JohnWords all, int first, int last, double now)
        {
            (_all, First, Last, _born) = (all, first, last, now);
            (IsHitTestVisible, ClipToBounds, IsVisible, RenderTransform) = (false, false, false, _slide);
        }

        /// <summary>True when it is at its place.</summary>
        public bool Step(double now)
        {
            var t = now - _born - Wait;
            if (t < 0) return false;
            IsVisible = true;
            var at = Math.Min(t / Slides, 1) * (Spring.Length - 1);
            var i = Math.Min((int)at, Spring.Length - 2);
            _slide.X = (FromRight ? -From : From) * (1 - (Spring[i] + (Spring[i + 1] - Spring[i]) * (at - i)));
            var clear = Keyframes.Clear.Ease(Math.Min(t / Clears, 1));
            Opacity = clear;
            // A page's blur is given as its sigma; here a radius r has a sigma of .2887 r + .5.
            var radius = (Blur * (1 - clear) - .5) / .288675;
            Effect = radius > 0 ? new ImmutableBlurEffect(radius) : null;
            return t >= Slides;
        }

        public override void Render(DrawingContext context)
        {
            if (Last < _all.Count) _all.Draw(context, _all._words[First].Start, _all._words[Last].End, new Point(-Bounds.X, -Bounds.Y));
        }
    }
}

/// <summary>A screen reader gets the automation name as text, and hears when it changes.</summary>
sealed class NamedPeer : ControlAutomationPeer
{
    public NamedPeer(Control owner) : base(owner) => owner.PropertyChanged += (_, e) =>
    {
        if (e.Property == AutomationProperties.NameProperty) RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue, e.NewValue);
    };

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
}
