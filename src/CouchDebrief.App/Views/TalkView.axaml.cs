using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

/// <summary>The coach alone, as a conversation: takes, summaries, questions and answers, oldest on top. The window's default view.</summary>
public partial class TalkView : UserControl
{
    MainViewModel? _vm;
    TranslateTransform Slide => (TranslateTransform)Lines.RenderTransform!;

    public TalkView()
    {
        InitializeComponent();
        // A scroll says what is being read; a new layout (a bubble came or grew, the window got another size) only puts that back. The layout
        // moves the offset too when the thread gets shorter: the sizes tell the two apart.
        Thread.PropertyChanged += (_, e) => { if (e.Property == ScrollViewer.OffsetProperty && !_puttingBack && _laid == (Thread.Extent, Thread.Viewport)) Read(); };
        Thread.ScrollChanged += (_, _) =>
        {
            if (_laid == (Thread.Extent, Thread.Viewport)) return;
            _laid = (Thread.Extent, Thread.Viewport);
            PutBack();
        };
        Thread.ScrollChanged += (_, _) => { if (_vm?.HasLateLine == true) Dispatcher.UIThread.Post(Look, DispatcherPriority.Background); };
        // With that room under the newest line there is nowhere to scroll, and still the player wants to go down: then it goes, and the end is followed.
        Thread.AddHandler(PointerWheelChangedEvent, (_, e) => { if (e.Delta.Y < 0) Down(); }, RoutingStrategies.Tunnel);
        Thread.AddHandler(KeyDownEvent, (_, e) => { if (e.Key is Key.Down or Key.PageDown or Key.End) Down(); }, RoutingStrategies.Tunnel);
        Items.AddHandler(LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(PassFocusOn, DispatcherPriority.Background));
    }

    bool _beside;
    double _coach = 168;
    /// <summary>The window seats him: next to the dashboard he grows with the pane.</summary>
    /// <param name="tight">The pane is too narrow for a line with buttons beside it.</param>
    public void Seat(bool beside, double coach, bool tight)
    {
        Classes.Set("tight", tight);
        if ((_beside, _coach) == (beside, coach)) return;
        (_beside, _coach) = (beside, coach);
        Arrange();
    }

    /// <summary>Nothing said yet: a greeting in the middle. Else the thread, with him at the lower left.</summary>
    void Arrange()
    {
        var greet = _vm?.TalkEmpty == true;
        Classes.Set("greet", greet);
        Classes.Set("beside", _beside);
        MaxWidth = greet ? 700 : _beside ? 1160 : 860;
        Lines.Margin = new(greet ? 12 : 0, 0, 12, Lines.Margin.Bottom);
        Bottom.Margin = new(greet ? 12 : 14, 14, 12, 20);
        // Row 0 is what there is room for, row 1 the greeting, row 2 the field, row 3 air under a greeting.
        Root.RowDefinitions = new(greet ? "*,Auto,Auto,*" : "*,Auto,Auto,0");
        if (greet) Root.RowDefinitions[0].MinHeight = 180;
        Grid.SetColumnSpan(John, greet ? 2 : 1);
        (John.Width, John.Height, John.HorizontalAlignment) = greet ? (240, 180, HorizontalAlignment.Center) : (_coach, _coach * 0.75, HorizontalAlignment.Left);
        Grid.SetRow(Thread, greet ? 1 : 0);
        Late.Margin = new(0, Air, 12, 0);
        Thread.Margin = new(0, Above, 0, 0);
        foreach (var c in (Control[])[Thread, Bottom]) { Grid.SetColumn(c, greet ? 0 : 1); Grid.SetColumnSpan(c, greet ? 2 : 1); }
    }

    /// <summary>The line about an added game has its own room above the thread.</summary>
    double Above => Late.IsVisible ? 40 + Air : 0;
    /// <summary>Beside the dashboard the conversation goes up to the top of the window.</summary>
    double Air => _beside ? 12 : 0;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel vm || vm == _vm) return;
        _vm = vm;
        vm.Talk.CollectionChanged += OnTalk;
        _newest = vm.Talk.LastOrDefault();
        vm.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName == nameof(vm.TalkEmpty) && Classes.Contains("greet") != vm.TalkEmpty) Arrange();
            if (a.PropertyName == nameof(vm.HasLateLine)) { if (!vm.HasLateLine) Late.IsVisible = false; Dispatcher.UIThread.Post(Look, DispatcherPriority.Background); }
            if (a.PropertyName == nameof(vm.GameRunning) && vm.GameRunning) Still();
            if (a.PropertyName == nameof(vm.Watches)) Busy();
        };
        vm.Reveal += item => Dispatcher.UIThread.Post(() => { UpdateLayout(); Items.ContainerFromItem(item)?.BringIntoView(); }, DispatcherPriority.Background);
        Arrange();
        Busy();
        Dispatcher.UIThread.Post(Thread.ScrollToEnd, DispatcherPriority.Background);
    }

    /// <summary>What opens or folds older chat stays under the pointer: the place of the pressed button before the change.</summary>
    (TalkItem Item, double Y)? _hold;
    void OnFold(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: TalkItem item } && PlaceOf(item, this) is { } y) _hold = (item, y);
    }
    double? PlaceOf(TalkItem item, Visual within) => Items.ContainerFromItem(item)?.TranslatePoint(default, within)?.Y;

    /// <summary>A game that was added and can be read where it stands needs no line about it. Else the line shows, and the thread makes room
    /// for it at the top without moving a word of what is being read.</summary>
    void Look()
    {
        if (_vm is not { } vm || _changing || !InSight) return; // in the middle of a change: that looks again when it is done
        foreach (var t in vm.Talk.OfType<TalkTake>().Where(t => t.JustAdded).ToList())
            if (Items.ContainerFromItem(t) is { } c && PlaceOf(t, Thread) is { } y && y >= -12 && y + c.Bounds.Height <= Thread.Viewport.Height) vm.Saw(t); // 12: the air above its label
        Late.IsVisible = vm.HasLateLine;
        if (Above - Thread.Margin.Top == 0) return;
        Thread.Margin = new(0, Above, 0, 0);
        UpdateLayout();
        PutBack();
    }

    void OnPressed(object? sender, RoutedEventArgs e) => Ask.OnPressed(sender, e);

    /// <summary>Everything at its place at once, also in the middle of a push.</summary>
    void Still()
    {
        Slide.Transitions = null;
        Slide.Y = 0;
    }

    /// <summary>The bubbles that are on the page.</summary>
    internal readonly List<CoachBubble> Bubbles = [];
    /// <summary>Drawings and words may move: animations are on, and someone can see them.</summary>
    internal bool Moves => MainWindow.Motion && InSight;

    /// <summary>A bubble began or ended his writing, or he began or ended watching a match. The bubble he works on says what his hands do, also
    /// while the last words of the one before still slide to their place.</summary>
    internal void Busy()
    {
        if (_vm is null) return;
        John.Typing = Bubbles.Find(b => b.Live) is { } live ? live.Typing : Bubbles.Any(b => b.Typing);
        var eyes = _vm.Watches && !John.Typing;
        if (Watching.IsVisible == eyes) return;
        Watching.IsVisible = eyes;
        Classes.Set("watches", eyes);
        Sight();
    }

    /// <summary>The window or this view came into sight or went out of it: what moves ends at its place, or goes on.</summary>
    void Sight() { foreach (var b in Bubbles.ToArray()) b.Sight(); }

    /// <summary>The link in the thread that has the focus, and how it got it.</summary>
    (Button Link, TalkItem Item, NavigationMethod How)? _on;

    void OnFocus(object? sender, FocusChangedEventArgs e) =>
        _on = e.Source is Button { DataContext: TalkItem item } b && Items.IsVisualAncestorOf(b) ? (b, item, e.NavigationMethod) : null;

    /// <summary>The links under the newest bubble go when something newer comes in. The focus goes on to the same link beside that take, or to the
    /// question field, or Tab would start over at the top. Behind another window it waits until this one is in front: a focus set there would
    /// take the keys from the other one.</summary>
    void PassFocusOn()
    {
        if (_on is not var (link, item, how) || link.IsEffectivelyVisible || !IsEffectivelyVisible || _window is not { IsActive: true } w) return;
        if (w.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true } on && TopLevel.GetTopLevel(on) == w) { _on = null; return; }
        static IEnumerable<Button> Shown(Visual? v) => v?.GetVisualDescendants().OfType<Button>().Where(b => b is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }) ?? [];
        var next = Shown(Items.ContainerFromItem(item)).OrderByDescending(b => Equals(b.Content, link.Content)).FirstOrDefault() ?? Ask.Entry ?? Shown(w).FirstOrDefault();
        next?.Focus(how);
    }

    Window? _window;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null) return;
        _window.PropertyChanged += OnWindow;
        _window.Activated += OnActivated;
        _window.AddHandler(GotFocusEvent, OnFocus, handledEventsToo: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is null) return;
        _window.PropertyChanged -= OnWindow;
        _window.Activated -= OnActivated;
        _window.RemoveHandler(GotFocusEvent, OnFocus);
    }

    void OnActivated(object? sender, EventArgs e) => Dispatcher.UIThread.Post(PassFocusOn, DispatcherPriority.Background);

    void OnWindow(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) Shown(); }

    /// <summary>A game can have been added while nobody could see it: the line about it waits for this.</summary>
    void Shown()
    {
        Still();
        Sight();
        Dispatcher.UIThread.Post(Sight); // a window that comes back shows its content a moment later
        Dispatcher.UIThread.Post(Look, DispatcherPriority.Background);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && Lines is not null) Shown();
    }

    /// <summary>A window that is not drawn stops its transitions half way: a push ends there at once, and none starts.</summary>
    bool InSight => IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsVisible: true } w && w.WindowState != WindowState.Minimized;

    /// <summary>The sizes the thread was last laid out with.</summary>
    (Size Extent, Size Viewport) _laid;
    /// <summary>Empty room under the newest line, so that what is being read stays where it is when something below it goes or gets smaller, as the
    /// eyes, the pitch and the dots do. It goes as soon as it is not needed, and a taller window shows more of the thread, not this.</summary>
    double Spare { get => Lines.Margin.Bottom; set { if (Math.Abs(Spare - value) > .01) Lines.Margin = new(Lines.Margin.Left, 0, Lines.Margin.Right, value); } }
    /// <summary>At the newest line. Else what is being read, and its place in the window: the whole bubbles in sight, from the top.</summary>
    bool _atEnd = true, _puttingBack;
    double End => Thread.Extent.Height - Thread.Viewport.Height;
    bool EndInSight => Thread.Offset.Y >= End - 2;
    List<(TalkItem Item, double Y)> _reading = [];
    /// <summary>Where the thread ends in the window, and where it did when that was read.</summary>
    double Foot => Origin + Thread.Offset.Y + Thread.Viewport.Height;
    double _foot;
    double Top(Control c) => c.TranslatePoint(default, Lines)?.Y ?? 0;
    /// <summary>Where the thread's first line would be in the window. A push that is still moving does not count.</summary>
    double Origin => (TopLevel.GetTopLevel(this) is { } w ? Thread.TranslatePoint(default, w)?.Y ?? 0 : 0) - Thread.Offset.Y;

    /// <summary>The first whole bubble: one that is cut off at the top is not what is being read, and a replay saved late can go in right under it.
    /// The next ones are for when it goes: a full conversation drops its oldest.</summary>
    void Read()
    {
        _atEnd = EndInSight;
        _foot = Foot;
        Spare = _atEnd ? 0 : Math.Clamp(Thread.Offset.Y - End + Spare, 0, Spare);
        var seen = Items.GetRealizedContainers().Where(c => Top(c) + c.Bounds.Height > Thread.Offset.Y).OrderBy(Top).ToList();
        var whole = seen.Where(c => Top(c) >= Thread.Offset.Y && Top(c) < Thread.Offset.Y + Thread.Viewport.Height).ToList();
        _reading = [.. (whole.Count > 0 ? whole : seen.Take(1)).Where(c => c.DataContext is TalkItem).Select(c => ((TalkItem)c.DataContext!, Origin + Top(c)))];
    }

    void Down()
    {
        if (Spare == 0 || !EndInSight) return;
        _atEnd = true;
        PutBack();
    }

    /// <summary>The newest line stays in sight, and what is being read stays where it is on screen, whatever came, went or grew.</summary>
    void PutBack()
    {
        _puttingBack = true;
        var (bubble, y) = _reading.Select(r => (Items.ContainerFromItem(r.Item), r.Y)).FirstOrDefault(r => r.Item1 is not null);
        _atEnd |= !_changing && _reading.Count > 0 && bubble is null;
        if (_atEnd) { Spare = 0; Thread.ScrollToEnd(); }
        else if (bubble is not null)
        {
            var to = Thread.Offset.Y + Origin + Top(bubble) - y;
            Spare = Foot > _foot + .5 ? 0 : Math.Max(0, to - End + Spare); // laid out next, in the same frame, and that puts it back again
            Thread.Offset = Thread.Offset.WithY(to);
        }
        _puttingBack = false;
    }

    bool _changing;
    TalkItem? _newest;

    /// <summary>A new bubble pushes the others up. Only the place moves; the words are there from the first frame. One change of the conversation
    /// raises this for each bubble that comes or goes, so what is on screen is looked at once, before, and answered once, after the layout.</summary>
    void OnTalk(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems?.OfType<TalkQuestion>().Any() == true) _atEnd = true; // your own question is always in sight
        if (_changing) return;
        _changing = true;
        _atEnd |= EndInSight && Spare == 0; // also when a bigger window brought it there
        var height = Lines.Bounds.Height;
        Dispatcher.UIThread.Post(() =>
        {
            var (hold, came) = (_hold, _newest != _vm!.Talk.LastOrDefault());
            (_hold, _newest) = (null, _vm!.Talk.LastOrDefault());
            Still();
            UpdateLayout(); // the change is not laid out yet when no frame came between
            _changing = false;
            Dispatcher.UIThread.Post(Look, DispatcherPriority.Background);
            if (hold is var (item, y) && PlaceOf(item, this) is { } moved)
            {
                Thread.Offset = Thread.Offset.WithY(Thread.Offset.Y + moved - y);
                Read();
                return;
            }
            PutBack();
            if (!_atEnd) return;
            var by = Math.Min(Lines.Bounds.Height - height, 240);
            if (!came || !MainWindow.Motion || _vm!.GameRunning || !InSight || height <= 0 || by <= 1) return;
            Slide.Y = by;
            Slide.Transitions = [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
            Slide.Y = 0;
        }, DispatcherPriority.Background);
    }
}
