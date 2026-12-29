using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Threading;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.Views;

/// <summary>
/// The save reminder over the game. It must cost the game nothing: a still picture, no animated coach, no timer that redraws, and
/// the window is made when it shows and closed when it goes. It never takes the focus, a click or a controller press.
/// </summary>
sealed class ReminderWindow : PopupWindow
{
    const int Rise = 8;
    static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(200);

    readonly bool _motion = MainWindow.Motion;
    readonly Border _root = new() { Padding = new Thickness(0, 0, 0, Rise) }; // room for the rise, or the window would cut the card
    readonly Screen? _screen;
    readonly double _rise; // as tall as it is on the screen: Windows' text size scales it too

    public ReminderWindow(double textScale = 1)
    {
        Title = "Couch Debrief reminder";
        Content = new Decorator { Child = _root }; // the text size scales the outer one, the rise moves the inner one
        _rise = Rise * Math.Max(textScale, 1);
        Accessibility.ScaleText(this, textScale);
        AutomationProperties.SetLiveSetting(_root, AutomationLiveSetting.Polite);
        _screen = (OperatingSystem.IsWindows() ? GameScreen() : null) ?? Screens.Primary;
        if (OperatingSystem.IsWindows()) LetEverythingThrough();
        if (_motion)
        {
            _root.Opacity = 0;
            _root.RenderTransform = TransformOperations.Parse($"translateY({Rise}px)");
            _root.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = Fade, Easing = new CubicEaseOut() },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Fade, Easing = new CubicEaseOut() },
            ];
        }
        SizeChanged += (_, _) => Place(Bounds.Size);
        Opened += (_, _) =>
        {
            Place(Bounds.Size);
            _root.Opacity = 1;
            _root.RenderTransform = TransformOperations.Parse("none");
        };
    }

    /// <summary>Shows the line, in a new window or in place of the one there.</summary>
    public void Say(ReminderShows what, Settings settings)
    {
        var line = SaveReminder.Line(what, settings.CoachTone);
        _root.Child = Body(line, settings);
        AutomationProperties.SetName(_root, line);
        if (IsVisible) return;
        var content = (Control)Content!;
        content.Measure(Size.Infinity);
        Place(content.DesiredSize); // before it shows, so it never flashes elsewhere
        Show();
    }

    public void FadeOut()
    {
        if (!_motion) { Close(); return; }
        _root.Opacity = 0;
        DispatcherTimer.RunOnce(Close, Fade);
    }

    void Place(Size me)
    {
        if (_screen is not { } screen) return;
        Position = Corner(screen.Bounds, screen.Scaling, me, _rise);
    }

    /// <summary>Where the window goes on this screen, in physical pixels. The game's chat and friends icons take the lowest 8% of the
    /// screen's height (seen at 5120x2160 only), whatever the display scaling is, so the card stays above 9%.</summary>
    internal static PixelPoint Corner(PixelRect area, double scale, Size me, double rise)
    {
        var gap = Math.Max(64 * scale, 0.09 * area.Height);
        return new(area.Right - (int)((me.Width + 32) * scale), area.Bottom - (int)((me.Height - rise) * scale + gap));
    }

    /// <summary>The tone's own portrait and the line. The type is 24: read from a couch, over a game, in two seconds.</summary>
    static Border Body(string line, Settings s) => Card(new Thickness(14, 14, 22, 14), new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 16,
        Children =
        {
            new Avalonia.Svg.Skia.Svg(new Uri("avares://CouchDebrief/"))
            {
                Source = JohnTint.Load(CoachArt.Path(s.CoachVariant, $"john-tone-{s.CoachTone.ToString().ToLowerInvariant()}.svg"), CoachTone.Honest),
                Width = 80, Height = 80, VerticalAlignment = VerticalAlignment.Center,
            },
            new TextBlock
            {
                Text = line, FontFamily = (FontFamily)Application.Current!.FindResource("DisplayFont")!, FontWeight = FontWeight.SemiBold,
                FontSize = 24, LineHeight = 30, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Foreground = Resource("PaperBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            },
        },
    });

    // ---- Windows only ----

    const uint WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000, LWA_ALPHA = 2;
    const int GWL_EXSTYLE = -20;

    const uint Through = WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE;

    /// <summary>What is wrong with the opened window, for the trace; null when clicks go through and it can be seen.</summary>
    internal static string? NotThrough(uint exStyle, bool alphaSet) =>
        (exStyle & Through) != Through ? $"The save reminder can take clicks or the focus: extended style 0x{exStyle:X8}, wanted 0x{Through:X8}"
        : !alphaSet ? "The save reminder may be invisible: its alpha was not set" : null;

    /// <summary>Clicks go to the game below, and nothing can activate the window. Only a layered window lets clicks through to another
    /// program, and a layered window stays invisible until its alpha is set.</summary>
    void LetEverythingThrough()
    {
        Win32Properties.AddWindowStylesCallback(this, (style, ex) => (style, ex | Through));
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is not { } me) return;
            var alpha = SetLayeredWindowAttributes(me.Handle, 0, 255, LWA_ALPHA);
            if (NotThrough((uint)GetWindowLongW(me.Handle, GWL_EXSTYLE), alpha) is { } problem) Trace.TraceError(problem);
        };
    }

    /// <summary>The screen the game is on; null when its window cannot be found.</summary>
    [SupportedOSPlatform("windows")]
    Screen? GameScreen()
    {
        Screen? found = null;
        foreach (var p in Process.GetProcessesByName(RocketLeague.RocketLeague.Definition().ProcessName))
            using (p)
                try
                {
                    if (p.MainWindowHandle is not 0 and var game && GetWindowRect(game, out var r))
                        found ??= Screens.ScreenFromPoint(new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2));
                }
                catch (InvalidOperationException) { } // it closed just now
        return found;
    }

    struct Rect4 { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(nint window, out Rect4 rect);

    [DllImport("user32.dll")]
    static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll")]
    static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);
}
