using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace CouchDebrief.App.Views;

/// <summary>A small card in a corner of the screen: borderless, on top, not in the taskbar, and it never takes the focus.</summary>
class PopupWindow : Window
{
    public PopupWindow()
    {
        WindowDecorations = WindowDecorations.None;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
    }

    public static IBrush Resource(string key) => (IBrush)Application.Current!.FindResource(key)!;

    public static Border Card(Thickness padding, Control child) => new()
    {
        Background = Resource("CushionBrush"), BorderBrush = Resource("SeamBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
        Padding = padding, Child = child,
    };
}
