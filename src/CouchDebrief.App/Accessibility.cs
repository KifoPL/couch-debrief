using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;

namespace CouchDebrief.App;

/// <summary>
/// Windows' own accessibility settings, which the hand-picked palette and fixed font sizes would otherwise ignore: high contrast
/// swaps the palette for black, white and yellow, and "Make text bigger" scales every window by the same factor.
/// </summary>
static class Accessibility
{
    /// <summary>High contrast: every brush the app draws with, keyed as in App.axaml. Shape and letters still carry the meaning
    /// (arrows, W/L, "Fix this next"), so collapsing the colours loses nothing.</summary>
    static readonly Dictionary<string, Color> HighContrast = new()
    {
        ["RoomBrush"] = Colors.Black,
        ["CushionBrush"] = Colors.Black,
        ["SeamBrush"] = Colors.White,
        ["ShellBrush"] = Color.Parse("#FFFF00"),
        ["MarigoldBrush"] = Color.Parse("#FFFF00"),
        ["CouchBrush"] = Color.Parse("#00FFFF"),
        ["PaperBrush"] = Colors.White,
        ["MutedTextBrush"] = Colors.White,
        ["WinBrush"] = Color.Parse("#00FFFF"),
        ["LossBrush"] = Colors.White,
        ["InkBrush"] = Colors.Black,
        ["PlayerBrush"] = Colors.Black,
        ["TeamBlueBrush"] = Color.Parse("#00FFFF"),
        ["TeamOrangeBrush"] = Color.Parse("#FFFF00"),
        ["TeamInkBrush"] = Colors.Black,
    };

    /// <summary>Recolours the app's brushes in place when Windows asks for high contrast. Call before the first window opens.</summary>
    public static void ApplyContrast(Application app)
    {
        if (app.PlatformSettings?.GetColorValues().ContrastPreference != ColorContrastPreference.High) return;
        foreach (var (key, color) in HighContrast)
            if (app.Resources.TryGetResource(key, null, out var brush) && brush is SolidColorBrush b) b.Color = color;
    }

    /// <summary>Windows' "Text size" (Settings, Accessibility), 1 to 2.25; 1 where it can't be read.</summary>
    public static double TextScale()
    {
        if (!OperatingSystem.IsWindows()) return 1;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return key?.GetValue("TextScaleFactor") is int percent and >= 100 and <= 225 ? percent / 100.0 : 1;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return 1; }
    }

    /// <summary>Room for the title bar, which is not part of a window's height.</summary>
    const double TitleBar = 32;

    /// <summary>Scales a window's content by Windows' text size, so a player who made text bigger gets bigger text here too.</summary>
    public static void ScaleText(Window window, double scale)
    {
        if (scale <= 1 || window.Content is not Control content) return;
        window.Content = null;
        window.Content = new LayoutTransformControl { LayoutTransform = new ScaleTransform(scale, scale), Child = content };
        // The smallest size is capped too, or big text pushes the bottom of the window off the screen.
        var (width, height) = (1600.0, 1000.0);
        if (window.Screens.Primary is { } screen)
        {
            var free = screen.WorkingArea.Size.ToSize(screen.Scaling);
            (width, height) = (Math.Min(width, free.Width), Math.Min(height, free.Height - TitleBar));
        }
        window.MinWidth = Math.Min(window.MinWidth * scale, width);
        window.MinHeight = Math.Min(window.MinHeight * scale, height);
        window.Width = Math.Min(window.Width * scale, width);
        window.Height = Math.Min(window.Height * scale, height);
    }
}
