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

    /// <summary>Scales a window's content by Windows' text size, so a player who made text bigger gets bigger text here too.</summary>
    public static void ScaleText(Window window, double scale)
    {
        if (scale <= 1 || window.Content is not Control content) return;
        window.Content = null;
        window.Content = new LayoutTransformControl { LayoutTransform = new ScaleTransform(scale, scale), Child = content };
        window.Width = Math.Min(window.Width * scale, 1600);
        window.Height = Math.Min(window.Height * scale, 1000);
        window.MinWidth *= scale;
        window.MinHeight *= scale;
    }
}
