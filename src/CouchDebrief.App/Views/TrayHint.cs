using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CouchDebrief.App.Views;

/// <summary>
/// The one-time note after the first close: a small card in the corner above the tray, for a few seconds. Avalonia's tray icon
/// has no balloon, and a toast would need an app identity, so it is a <see cref="PopupWindow"/>.
/// </summary>
static class TrayHint
{
    public static void Show()
    {
        var card = PopupWindow.Card(new Thickness(18, 12), new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = "Still here, in the tray.", FontWeight = FontWeight.SemiBold, Foreground = PopupWindow.Resource("PaperBrush") },
                new TextBlock
                {
                    Text = "Couch Debrief keeps watching for Rocket League. Quit from the tray menu.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = PopupWindow.Resource("MutedTextBrush"),
                },
            },
        });
        card.MaxWidth = 320;
        var window = new PopupWindow { Content = card };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(window, Avalonia.Automation.AutomationLiveSetting.Polite);
        window.Opened += (_, _) =>
        {
            // Bottom right of the screen the tray is on, above the taskbar.
            if (window.Screens.Primary is { } screen)
            {
                var area = screen.WorkingArea;
                var size = PixelSize.FromSize(window.Bounds.Size, screen.Scaling);
                var gap = (int)(16 * screen.Scaling);
                window.Position = new PixelPoint(area.Right - size.Width - gap, area.Bottom - size.Height - gap);
            }
        };
        window.PointerPressed += (_, _) => window.Close();
        window.Show();
        DispatcherTimer.RunOnce(window.Close, TimeSpan.FromSeconds(7));
    }
}
