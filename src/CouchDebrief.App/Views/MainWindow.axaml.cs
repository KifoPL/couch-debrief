using Avalonia.Controls;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

public partial class MainWindow : Window
{
    // John blinks every few seconds while the window is up: a 140 ms snap to the blink pose, no tween.
    readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly Random _random = new();

    /// <summary>Off in headless screenshots, so a frame never catches a take mid-fade.</summary>
    public static bool Motion { get; set; } = true;

    public MainWindow()
    {
        InitializeComponent();
        if (Motion) Scroll.Classes.Add("motion");
        _blink.Tick += async (_, _) =>
        {
            _blink.Interval = TimeSpan.FromSeconds(3 + _random.NextDouble() * 4);
            if (!IsVisible || DataContext is not MainViewModel { CanBlink: true }) return;
            JohnBlink.IsVisible = true;
            JohnArt.IsVisible = false;
            await Task.Delay(140);
            JohnBlink.IsVisible = false;
            JohnArt.IsVisible = true;
        };
        Opened += (_, _) => _blink.Start();
        Closed += (_, _) => _blink.Stop();
    }

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
