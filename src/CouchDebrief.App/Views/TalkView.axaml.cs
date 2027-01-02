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
        // At the newest line it stays there while bubbles come and grow; scrolled back, the reading place holds.
        Thread.ScrollChanged += (_, e) =>
        {
            if (e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0 || e.OffsetDelta.Y < 0) return; // a scroll up in the same frame counts
            var end = Thread.Extent.Height - e.ExtentDelta.Y - (Thread.Viewport.Height - e.ViewportDelta.Y);
            if (Thread.Offset.Y - e.OffsetDelta.Y >= end - 2) Thread.ScrollToEnd();
        };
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
        Lines.Margin = new(greet ? 12 : 0, 0, 12, 0);
        Bottom.Margin = new(greet ? 12 : 14, 14, 12, 20);
        // Row 0 is what there is room for, row 1 the greeting, row 2 the field, row 3 air under a greeting.
        Root.RowDefinitions = new(greet ? "*,Auto,Auto,*" : "*,Auto,Auto,0");
        if (greet) Root.RowDefinitions[0].MinHeight = 180;
        Grid.SetColumnSpan(John, greet ? 2 : 1);
        (John.Width, John.Height, John.HorizontalAlignment) = greet ? (240, 180, HorizontalAlignment.Center) : (_coach, _coach * 0.75, HorizontalAlignment.Left);
        Grid.SetRow(Thread, greet ? 1 : 0);
        foreach (var c in (Control[])[Thread, Bottom]) { Grid.SetColumn(c, greet ? 0 : 1); Grid.SetColumnSpan(c, greet ? 2 : 1); }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel vm || vm == _vm) return;
        _vm = vm;
        vm.Talk.CollectionChanged += OnTalk;
        vm.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName == nameof(vm.TalkEmpty) && Classes.Contains("greet") != vm.TalkEmpty) Arrange();
            if (a.PropertyName == nameof(vm.GameRunning) && vm.GameRunning) Still();
        };
        Arrange();
        Dispatcher.UIThread.Post(Thread.ScrollToEnd, DispatcherPriority.Background);
    }

    void OnPressed(object? sender, RoutedEventArgs e) => Ask.OnPressed(sender, e);

    /// <summary>Everything at its place at once, also in the middle of a push.</summary>
    void Still()
    {
        Slide.Transitions = null;
        Slide.Y = 0;
    }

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

    void OnWindow(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) Still(); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && Lines is not null) Still();
    }

    /// <summary>A window that is not drawn stops its transitions half way: a push ends there at once, and none starts.</summary>
    bool InSight => IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsVisible: true } w && w.WindowState != WindowState.Minimized;

    bool _changing, _toEnd;

    /// <summary>A new bubble pushes the others up. Only the place moves; the words are there from the first frame. One change of the conversation
    /// raises this for each bubble that comes or goes, so what is on screen is looked at once, before, and answered once, after the layout.</summary>
    void OnTalk(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems?.OfType<TalkQuestion>().Any() == true) _toEnd = true; // your own question is always in sight
        if (_changing) return;
        _changing = true;
        double Top(Control c) => c.TranslatePoint(default, Lines)?.Y ?? 0;
        _toEnd |= Thread.Offset.Y >= Thread.Extent.Height - Thread.Viewport.Height - 2;
        var height = Lines.Bounds.Height;
        var reading = Items.GetRealizedContainers().FirstOrDefault(c => Top(c) + c.Bounds.Height > Thread.Offset.Y);
        var top = reading is null ? 0 : Top(reading);
        Dispatcher.UIThread.Post(() =>
        {
            var toEnd = _toEnd;
            _changing = _toEnd = false;
            Still();
            UpdateLayout(); // the change is not laid out yet when no frame came between
            if (!toEnd)
            {
                // The oldest bubble leaves a long conversation: the one being read stays where it is.
                if (reading?.IsAttachedToVisualTree() == true) Thread.Offset = Thread.Offset.WithY(Thread.Offset.Y + Top(reading) - top);
                return;
            }
            Thread.ScrollToEnd();
            var by = Math.Min(Lines.Bounds.Height - height, 240);
            if (!MainWindow.Motion || _vm!.GameRunning || !InSight || height <= 0 || by <= 1) return;
            Slide.Y = by;
            Slide.Transitions = [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
            Slide.Y = 0;
        }, DispatcherPriority.Background);
    }
}
