using Avalonia.Controls;

namespace CouchDebrief.App.Views;

public partial class MainWindow : Window
{
    /// <summary>
    /// Off when Windows animations are off, and in headless screenshots so a frame never catches a take mid-fade. Off, John
    /// holds the static pose of his state and nothing loops.
    /// </summary>
    public static bool Motion { get; set; } = true;

    public MainWindow()
    {
        InitializeComponent();
        if (Motion) Scroll.Classes.Add("motion");
    }

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
