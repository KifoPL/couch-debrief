using Avalonia.Controls;

namespace CouchDebrief.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
